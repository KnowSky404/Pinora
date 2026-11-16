use pinora_core::selection::{ElementWindow, Point, Rect};

#[cfg(not(target_os = "windows"))]
pub fn element_rects(_: ElementWindow, _: Point) -> Vec<Rect> {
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
        core::Result,
        Win32::{
            Foundation::{HWND, RECT},
            Graphics::Dwm::{DwmGetWindowAttribute, DWMWA_EXTENDED_FRAME_BOUNDS},
            System::Com::{
                CoCreateInstance, CoInitializeEx, CoUninitialize, CLSCTX_INPROC_SERVER,
                COINIT_MULTITHREADED,
            },
            UI::{
                Accessibility::{
                    CUIAutomation8, IUIAutomation2, IUIAutomationCacheRequest,
                    IUIAutomationElement, IUIAutomationTreeWalker, TreeScope_Element,
                    UIA_BoundingRectanglePropertyId, UIA_IsOffscreenPropertyId,
                },
                WindowsAndMessaging::{GetWindowThreadProcessId, IsIconic, IsWindowVisible},
            },
        },
    };

    struct Request {
        target: ElementWindow,
        point: Point,
        deadline: Instant,
        reply: SyncSender<Vec<Rect>>,
    }

    static WORKER: OnceLock<Option<SyncSender<Request>>> = OnceLock::new();

    pub fn element_rects(target: ElementWindow, point: Point) -> Vec<Rect> {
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
        let request = Request {
            target,
            point,
            deadline: Instant::now() + Duration::from_millis(180),
            reply,
        };
        if worker.try_send(request).is_err() {
            crate::diagnostics::record("selection.elements.unavailable");
            return Vec::new();
        }
        // shortcut: a provider can ignore UIA timeouts, keep one isolated worker until it recovers or the app restarts.
        receiver
            .recv_timeout(Duration::from_millis(200))
            .unwrap_or_else(|_| {
                crate::diagnostics::record("selection.elements.timeout");
                Vec::new()
            })
    }

    fn run(receiver: Receiver<Request>) -> Result<()> {
        // SAFETY: this dedicated thread owns its COM apartment and all UIA objects for their full lifetime.
        unsafe {
            CoInitializeEx(None, COINIT_MULTITHREADED).ok()?;
        }
        scopeguard::defer! { unsafe { CoUninitialize() }; }
        // SAFETY: UIA is an in-process COM client; all interfaces stay on this initialized MTA thread.
        let automation: IUIAutomation2 =
            unsafe { CoCreateInstance(&CUIAutomation8, None, CLSCTX_INPROC_SERVER)? };
        // SAFETY: valid thread-local COM objects; only geometry/visibility are requested and no UI actions are invoked.
        let (cache, walker) = unsafe {
            automation.SetAutoSetFocus(false)?;
            automation.SetConnectionTimeout(100)?;
            automation.SetTransactionTimeout(100)?;
            let cache = automation.CreateCacheRequest()?;
            cache.SetTreeScope(TreeScope_Element)?;
            cache.AddProperty(UIA_BoundingRectanglePropertyId)?;
            cache.AddProperty(UIA_IsOffscreenPropertyId)?;
            (cache, automation.RawViewWalker()?)
        };
        for request in receiver {
            let rectangles = inspect(&automation, &cache, &walker, &request).unwrap_or_default();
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

    fn tree_element(result: Result<IUIAutomationElement>) -> Result<Option<IUIAutomationElement>> {
        match result {
            Ok(element) => Ok(Some(element)),
            // windows-rs represents a successful null COM result as Error::empty() with S_OK.
            Err(error) if error.code().is_ok() => Ok(None),
            Err(error) => Err(error),
        }
    }

    fn inspect(
        automation: &IUIAutomation2,
        cache: &IUIAutomationCacheRequest,
        walker: &IUIAutomationTreeWalker,
        request: &Request,
    ) -> Result<Vec<Rect>> {
        if Instant::now() >= request.deadline || !window_matches(request.target) {
            return Ok(Vec::new());
        }
        // SAFETY: the session supplied the checked HWND; all COM interfaces belong to this MTA thread.
        let mut parent = unsafe {
            automation
                .ElementFromHandleBuildCache(HWND(request.target.id as usize as *mut _), cache)?
        };
        let mut chain = vec![request.target.bounds];
        let mut visited = 0;
        for _ in 0..24 {
            let parent_bounds = *chain.last().unwrap();
            // SAFETY: live thread-local COM interfaces with the same cache request.
            let mut child =
                tree_element(unsafe { walker.GetFirstChildElementBuildCache(&parent, cache) })?;
            let mut best: Option<(IUIAutomationElement, Rect)> = None;
            while let Some(element) = child {
                visited += 1;
                if visited > 512 || Instant::now() >= request.deadline {
                    crate::diagnostics::record("selection.elements.budget");
                    return Ok(Vec::new());
                }
                // SAFETY: geometry and visibility were cached together for this returned interface.
                let bounds = unsafe {
                    (!element.CachedIsOffscreen()?.as_bool())
                        .then(|| element.CachedBoundingRectangle())
                        .transpose()?
                }
                .and_then(rect)
                .and_then(|rect| rect.intersection(parent_bounds))
                .filter(|rect| rect.contains(request.point));
                if let Some(bounds) = bounds {
                    if best.as_ref().is_none_or(|(_, previous)| {
                        u64::from(bounds.width) * u64::from(bounds.height)
                            < u64::from(previous.width) * u64::from(previous.height)
                    }) {
                        best = Some((element.clone(), bounds));
                    }
                }
                // SAFETY: traversal stays inside the supplied target's subtree.
                child = tree_element(unsafe {
                    walker.GetNextSiblingElementBuildCache(&element, cache)
                })?;
            }
            let Some((element, bounds)) = best else {
                if Instant::now() >= request.deadline || !window_matches(request.target) {
                    return Ok(Vec::new());
                }
                chain.reverse();
                return Ok(chain);
            };
            if bounds != parent_bounds {
                chain.push(bounds);
            }
            parent = element;
        }
        crate::diagnostics::record("selection.elements.depth_limit");
        Ok(Vec::new())
    }

    #[cfg(test)]
    mod tests {
        use super::*;
        use windows::{
            core::{Error, HRESULT},
            Win32::{
                Foundation::E_FAIL,
                UI::Accessibility::{UIA_E_ELEMENTNOTAVAILABLE, UIA_E_TIMEOUT},
            },
        };

        #[test]
        fn only_successful_null_results_end_a_tree_walk() {
            assert!(tree_element(Err(Error::empty())).unwrap().is_none());
            for code in [
                E_FAIL,
                HRESULT(UIA_E_ELEMENTNOTAVAILABLE as i32),
                HRESULT(UIA_E_TIMEOUT as i32),
            ] {
                assert_eq!(
                    tree_element(Err(Error::from_hresult(code)))
                        .unwrap_err()
                        .code(),
                    code
                );
            }
        }
    }
}
