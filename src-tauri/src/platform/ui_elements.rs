use pinora_core::selection::{ElementWindow, Point, Rect};

#[cfg(not(target_os = "windows"))]
pub fn element_rects(_: ElementWindow, _: Point, _: u64) -> Vec<Rect> {
    Vec::new()
}

#[cfg(target_os = "windows")]
pub use native::element_rects;

#[cfg(target_os = "windows")]
mod native {
    use super::*;
    use std::{
        sync::{
            mpsc::{sync_channel, Receiver, SyncSender},
            OnceLock,
        },
        time::{Duration, Instant},
    };
    use windows::{
        core::{Error, IUnknown, Interface, Result},
        Win32::{
            Foundation::{E_INVALIDARG, HWND, RECT},
            Graphics::Dwm::{DwmGetWindowAttribute, DWMWA_EXTENDED_FRAME_BOUNDS},
            System::{
                Com::{CoInitializeEx, CoTaskMemFree, CoUninitialize, COINIT_MULTITHREADED},
                Variant::{VariantClear, VARIANT, VT_DISPATCH, VT_EMPTY, VT_I4},
            },
            UI::{
                Accessibility::{AccessibleObjectFromWindow, IAccIdentity, IAccessible},
                WindowsAndMessaging::{
                    GetWindowThreadProcessId, IsIconic, IsWindowVisible, OBJID_CLIENT,
                },
            },
        },
    };

    struct Request {
        id: u64,
        queued: Instant,
        target: ElementWindow,
        point: Point,
        deadline: Instant,
        reply: SyncSender<Vec<Rect>>,
    }

    static WORKER: OnceLock<Option<SyncSender<Request>>> = OnceLock::new();

    pub fn element_rects(target: ElementWindow, point: Point, id: u64) -> Vec<Rect> {
        let worker = WORKER.get_or_init(|| {
            let (sender, receiver) = sync_channel(1);
            std::thread::Builder::new()
                .name("pinora-ui-elements".into())
                .spawn(move || {
                    if run(receiver).is_err() {
                        crate::diagnostics::record("selection.elements.worker.failed");
                    }
                })
                .ok()
                .map(|_| sender)
        });
        let Some(worker) = worker else {
            return Vec::new();
        };
        let (reply, receiver) = sync_channel(1);
        let queued = Instant::now();
        let request = Request {
            id,
            queued,
            target,
            point,
            deadline: queued + Duration::from_millis(180),
            reply,
        };
        if worker.try_send(request).is_err() {
            crate::diagnostics::record(&format!("selection.elements.unavailable query={id}"));
            return Vec::new();
        }
        // shortcut: a provider can stall a COM call, keep one isolated worker until it recovers or the app restarts.
        receiver
            .recv_timeout(Duration::from_millis(200))
            .unwrap_or_else(|_| {
                crate::diagnostics::record(&format!("selection.elements.timeout query={id}"));
                Vec::new()
            })
    }

    fn run(receiver: Receiver<Request>) -> Result<()> {
        // SAFETY: this dedicated thread owns its COM apartment and all accessibility objects for their full lifetime.
        unsafe {
            CoInitializeEx(None, COINIT_MULTITHREADED).ok()?;
        }
        scopeguard::defer! { unsafe { CoUninitialize() }; }
        for request in receiver {
            let started = Instant::now();
            crate::diagnostics::record(&format!(
                "selection.elements.native.start query={} queue_ms={}",
                request.id,
                started.duration_since(request.queued).as_millis()
            ));
            let rectangles = inspect(&request).unwrap_or_else(|error| {
                crate::diagnostics::record(&format!(
                    "selection.elements.native.failed query={} hresult={:08x}",
                    request.id,
                    error.code().0 as u32
                ));
                Vec::new()
            });
            crate::diagnostics::record(&format!(
                "selection.elements.native.completed query={} elapsed_ms={} count={}",
                request.id,
                started.elapsed().as_millis(),
                rectangles.len()
            ));
            let _ = request.reply.try_send(rectangles);
        }
        Ok(())
    }

    fn window_matches(target: ElementWindow) -> bool {
        let hwnd = HWND(target.id as usize as *mut _);
        let mut pid = 0;
        let mut bounds = RECT::default();
        // SAFETY: stale HWNDs are rejected by Windows; output pointers refer to live stack storage.
        unsafe {
            GetWindowThreadProcessId(hwnd, Some(&mut pid));
            if pid != target.pid
                || pid == std::process::id()
                || !IsWindowVisible(hwnd).as_bool()
                || IsIconic(hwnd).as_bool()
            {
                return false;
            }
            if DwmGetWindowAttribute(
                hwnd,
                DWMWA_EXTENDED_FRAME_BOUNDS,
                (&mut bounds as *mut RECT).cast(),
                std::mem::size_of::<RECT>() as u32,
            )
            .is_err()
            {
                return false;
            }
        }
        rect(bounds) == Some(target.bounds)
    }

    fn rect(bounds: RECT) -> Option<Rect> {
        pinora_core::selection::window_selection_rect([
            f64::from(bounds.left),
            f64::from(bounds.top),
            f64::from(bounds.right) - f64::from(bounds.left),
            f64::from(bounds.bottom) - f64::from(bounds.top),
        ])
    }

    fn identity(element: &IUnknown) -> Option<Vec<u8>> {
        let identity = element.cast::<IAccIdentity>().ok()?;
        let (mut bytes, mut length) = (std::ptr::null_mut(), 0);
        // SAFETY: the provider allocates an opaque identity with CoTaskMemAlloc; the guard always frees it.
        let result = unsafe { identity.GetIdentityString(0, &mut bytes, &mut length) };
        let _free = scopeguard::guard(bytes, |bytes| unsafe { CoTaskMemFree(Some(bytes.cast())) });
        if result.is_err() || bytes.is_null() || !(1..=4096).contains(&length) {
            return None;
        }
        // SAFETY: a successful provider result owns length readable bytes, bounded before copying.
        Some(unsafe { std::slice::from_raw_parts(bytes, length as usize) }.to_vec())
    }

    enum Hit {
        Child(i32),
        Object(IAccessible),
    }

    fn hit(value: &VARIANT) -> Result<Option<Hit>> {
        // SAFETY: read only the member selected by the VARIANT tag; cast retains its own reference.
        unsafe {
            let value = &value.Anonymous.Anonymous;
            match value.vt {
                VT_EMPTY => Ok(None),
                VT_I4 if value.Anonymous.lVal >= 0 => Ok(Some(Hit::Child(value.Anonymous.lVal))),
                VT_DISPATCH => value
                    .Anonymous
                    .pdispVal
                    .as_ref()
                    .map(|object| object.cast().map(Hit::Object))
                    .transpose(),
                _ => Err(Error::from_hresult(E_INVALIDARG)),
            }
        }
    }

    fn child_variant(id: i32) -> VARIANT {
        let mut value = VARIANT::default();
        // SAFETY: VT_I4 selects a scalar child ID and owns no allocation.
        unsafe {
            (*value.Anonymous.Anonymous).vt = VT_I4;
            (*value.Anonymous.Anonymous).Anonymous.lVal = id;
        }
        value
    }

    fn inspect(request: &Request) -> Result<Vec<Rect>> {
        if Instant::now() >= request.deadline || !window_matches(request.target) {
            return Ok(Vec::new());
        }
        let (Ok(x), Ok(y)) = (
            i32::try_from(request.point.x),
            i32::try_from(request.point.y),
        ) else {
            return Ok(Vec::new());
        };
        let started = Instant::now();
        let mut raw = std::ptr::null_mut();
        // SAFETY: this frozen HWND was checked; returned interface ownership stays in this apartment.
        unsafe {
            AccessibleObjectFromWindow(
                HWND(request.target.id as usize as *mut _),
                OBJID_CLIENT.0 as u32,
                &IAccessible::IID,
                &mut raw,
            )?;
        }
        if raw.is_null() {
            return Ok(Vec::new());
        }
        // SAFETY: a successful non-null out pointer owns one IAccessible reference.
        let root = unsafe { IAccessible::from_raw(raw) };
        let root_identity = root.cast::<IUnknown>()?;
        // MSAA may return different COM wrappers for the same accessible object.
        let root_key = identity(&root_identity);
        let mut element = root;
        let mut child_id = None;
        crate::diagnostics::record(&format!(
            "selection.elements.native.hit query={} root_ms={}",
            request.id,
            started.elapsed().as_millis()
        ));
        let hit_started = Instant::now();
        for _ in 0..8 {
            if Instant::now() >= request.deadline {
                return Ok(Vec::new());
            }
            // SAFETY: accHitTest takes physical screen coordinates; no focus/actions are requested.
            let value = unsafe { element.accHitTest(x, y)? };
            let value = scopeguard::guard(value, |mut value| {
                // SAFETY: this guard owns the provider's VARIANT, including any dispatch reference.
                unsafe {
                    let _ = VariantClear(&mut value);
                }
            });
            match hit(&value)? {
                Some(Hit::Child(id)) => {
                    child_id = Some(id);
                    break;
                }
                Some(Hit::Object(object)) => {
                    let next = object.cast::<IUnknown>()?;
                    let previous = element.cast::<IUnknown>()?;
                    if next == previous
                        || identity(&previous).is_some_and(|key| identity(&next) == Some(key))
                    {
                        child_id = Some(0);
                        break;
                    }
                    element = object;
                }
                None => return Ok(Vec::new()),
            }
        }
        let Some(mut child_id) = child_id else {
            return Ok(Vec::new());
        };
        crate::diagnostics::record(&format!(
            "selection.elements.native.parents query={} hit_ms={}",
            request.id,
            hit_started.elapsed().as_millis()
        ));
        let mut chain = Vec::new();
        for _ in 0..24 {
            if Instant::now() >= request.deadline {
                return Ok(Vec::new());
            }
            let candidate = element.cast::<IUnknown>()?;
            if child_id == 0
                && (candidate == root_identity
                    || root_key
                        .as_ref()
                        .is_some_and(|key| identity(&candidate).as_ref() == Some(key)))
            {
                if !window_matches(request.target) {
                    return Ok(Vec::new());
                }
                chain.push(request.target.bounds);
                return Ok(clip_chain(chain, request.point));
            }
            let (mut x, mut y, mut width, mut height) = (0, 0, 0, 0);
            // SAFETY: output storage is live and this scalar VARIANT carries the validated child ID.
            unsafe {
                element.accLocation(
                    &mut x,
                    &mut y,
                    &mut width,
                    &mut height,
                    &child_variant(child_id),
                )?;
            }
            let Some(bounds) = pinora_core::selection::window_selection_rect([
                f64::from(x),
                f64::from(y),
                f64::from(width),
                f64::from(height),
            ]) else {
                return Ok(Vec::new());
            };
            chain.push(bounds);
            if child_id != 0 {
                child_id = 0;
            } else {
                // SAFETY: only the parent chain of the hit object is read; failure rejects the whole result.
                element = unsafe { element.accParent()? }.cast()?;
            }
        }
        Ok(Vec::new())
    }

    fn clip_chain(mut chain: Vec<Rect>, point: Point) -> Vec<Rect> {
        let Some(mut parent) = chain.pop() else {
            return Vec::new();
        };
        if !parent.contains(point) {
            return Vec::new();
        }
        let mut clipped = vec![parent];
        for bounds in chain.into_iter().rev() {
            let Some(bounds) = bounds
                .intersection(parent)
                .filter(|bounds| bounds.contains(point))
            else {
                return Vec::new();
            };
            if bounds != parent {
                clipped.push(bounds);
            }
            parent = bounds;
        }
        clipped.reverse();
        clipped
    }

    #[cfg(test)]
    mod tests {
        use super::*;
        use windows::Win32::System::Variant::VT_BSTR;

        #[windows::core::implement(IAccIdentity)]
        struct TestIdentity;

        impl windows::Win32::UI::Accessibility::IAccIdentity_Impl for TestIdentity_Impl {
            fn GetIdentityString(
                &self,
                child: u32,
                bytes: *mut *mut u8,
                length: *mut u32,
            ) -> Result<()> {
                assert_eq!(child, 0);
                // SAFETY: the COM caller supplies output pointers and receives ownership of this task allocation.
                unsafe {
                    let allocation = windows::Win32::System::Com::CoTaskMemAlloc(3).cast::<u8>();
                    if allocation.is_null() {
                        return Err(Error::from_hresult(
                            windows::Win32::Foundation::E_OUTOFMEMORY,
                        ));
                    }
                    std::ptr::copy_nonoverlapping([1, 0, 2].as_ptr(), allocation, 3);
                    *bytes = allocation;
                    *length = 3;
                }
                Ok(())
            }
        }

        #[test]
        fn compares_opaque_msaa_identity_across_distinct_com_wrappers() {
            let first: IAccIdentity = TestIdentity.into();
            let second: IAccIdentity = TestIdentity.into();
            let first = first.cast::<IUnknown>().unwrap();
            let second = second.cast::<IUnknown>().unwrap();
            assert_ne!(first, second);
            assert_eq!(identity(&first), Some(vec![1, 0, 2]));
            assert_eq!(identity(&first), identity(&second));
        }

        #[test]
        fn hit_types_validate_child_ids_and_null_dispatch() {
            assert!(hit(&VARIANT::default()).unwrap().is_none());
            for id in [0, 1, i32::MAX] {
                assert!(
                    matches!(hit(&child_variant(id)).unwrap(), Some(Hit::Child(value)) if value == id)
                );
            }
            assert_eq!(hit(&child_variant(-1)).err().unwrap().code(), E_INVALIDARG);
            let mut value = VARIANT::default();
            // SAFETY: zero storage represents a null interface; no allocation is owned.
            unsafe {
                (*value.Anonymous.Anonymous).vt = VT_DISPATCH;
            }
            assert!(hit(&value).unwrap().is_none());
            unsafe {
                (*value.Anonymous.Anonymous).vt = VT_BSTR;
            }
            assert_eq!(hit(&value).err().unwrap().code(), E_INVALIDARG);
        }

        #[test]
        fn clips_to_every_ancestor_and_rejects_inconsistent_chains() {
            let window = Rect {
                x: -100,
                y: -100,
                width: 200,
                height: 200,
            };
            let panel = Rect {
                x: -20,
                y: -20,
                width: 40,
                height: 40,
            };
            let child = Rect {
                x: -30,
                y: -10,
                width: 20,
                height: 20,
            };
            let point = Point { x: -15, y: 0 };
            assert_eq!(
                clip_chain(vec![child, panel, panel, window], point),
                vec![
                    Rect {
                        x: -20,
                        y: -10,
                        width: 10,
                        height: 20
                    },
                    panel,
                    window,
                ]
            );
            assert!(clip_chain(vec![child, panel, window], Point { x: 10, y: 0 }).is_empty());
        }
    }
}
