// Adapted from xcap 0.9.8 (Apache-2.0); see licenses/xcap-APACHE-2.0.txt.
use std::{
    sync::{
        atomic::{AtomicBool, Ordering},
        mpsc::sync_channel,
        Arc, Mutex,
    },
    time::{Duration, Instant},
};

use image::RgbaImage;
use scopeguard::guard;
use windows::{
    core::{factory, IInspectable, Interface, BOOL},
    Foundation::TypedEventHandler,
    Graphics::{
        Capture::{Direct3D11CaptureFrame, Direct3D11CaptureFramePool, GraphicsCaptureItem},
        DirectX::{Direct3D11::IDirect3DDevice, DirectXPixelFormat},
        SizeInt32,
    },
    Win32::{
        Foundation::{HMODULE, LPARAM, RECT},
        Graphics::{
            Direct3D::D3D_DRIVER_TYPE_HARDWARE,
            Direct3D11::{
                D3D11CreateDevice, ID3D11Device, ID3D11Resource, ID3D11Texture2D, D3D11_BOX,
                D3D11_CPU_ACCESS_READ, D3D11_CREATE_DEVICE_BGRA_SUPPORT, D3D11_MAPPED_SUBRESOURCE,
                D3D11_MAP_READ, D3D11_SDK_VERSION, D3D11_TEXTURE2D_DESC, D3D11_USAGE_STAGING,
            },
            Dxgi::IDXGIDevice,
            Gdi::{EnumDisplayMonitors, HDC, HMONITOR},
        },
        System::WinRT::{
            Direct3D11::{CreateDirect3D11DeviceFromDXGIDevice, IDirect3DDxgiInterfaceAccess},
            Graphics::Capture::IGraphicsCaptureItemInterop,
        },
    },
};

// Serialize capture as well as device reuse: the immediate context is not thread-safe.
static GRAPHICS_DEVICE: Mutex<Option<ID3D11Device>> = Mutex::new(None);

fn create_device() -> Result<ID3D11Device, String> {
    crate::diagnostics::record("capture.wgc.device.create.begin");
    let mut device = None;
    // SAFETY: output pointers are valid and the selected driver is the system hardware driver.
    unsafe {
        D3D11CreateDevice(
            None,
            D3D_DRIVER_TYPE_HARDWARE,
            HMODULE::default(),
            D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            None,
            D3D11_SDK_VERSION,
            Some(&mut device),
            None,
            None,
        )
    }
    .map_err(|error| error.to_string())?;
    let device = device.ok_or("Could not create graphics device")?;
    crate::diagnostics::record("capture.wgc.device.create.end");
    Ok(device)
}

fn close_frame(frame: Direct3D11CaptureFrame) {
    let _ = frame.Close();
}

fn monitor_handle(id: u32) -> Result<HMONITOR, String> {
    struct Search {
        id: u32,
        found: Option<HMONITOR>,
        duplicate: bool,
    }
    unsafe extern "system" fn visit(handle: HMONITOR, _: HDC, _: *mut RECT, data: LPARAM) -> BOOL {
        // SAFETY: EnumDisplayMonitors invokes this synchronously with our live Search pointer.
        let search = unsafe { &mut *(data.0 as *mut Search) };
        if handle.0 as usize as u32 == search.id {
            search.duplicate |= search.found.is_some();
            search.found = Some(handle);
        }
        BOOL(1)
    }
    let mut search = Search {
        id,
        found: None,
        duplicate: false,
    };
    // SAFETY: the callback and Search remain valid for the synchronous enumeration.
    unsafe {
        EnumDisplayMonitors(
            None,
            None,
            Some(visit),
            LPARAM((&mut search as *mut Search) as isize),
        )
    }
    .ok()
    .map_err(|error| error.to_string())?;
    if search.duplicate {
        return Err("Duplicate display identifiers; refresh displays".into());
    }
    search
        .found
        .ok_or_else(|| "Display disconnected; refresh displays".into())
}

pub fn capture(id: u32, width: u32, height: u32) -> Result<RgbaImage, String> {
    crate::diagnostics::record(&format!("capture.wgc.start display_id={id}"));
    let started = Instant::now();
    let monitor = monitor_handle(id);
    let call_us = started.elapsed().as_micros();
    crate::diagnostics::record(&format!(
        "capture.wgc.monitor.checked display_id={id} call_us={call_us} ok={}",
        monitor.is_ok()
    ));
    let monitor = monitor?;
    let started = Instant::now();
    let interop = factory::<GraphicsCaptureItem, IGraphicsCaptureItemInterop>();
    let call_us = started.elapsed().as_micros();
    crate::diagnostics::record(&format!(
        "capture.wgc.factory.checked display_id={id} call_us={call_us} ok={}",
        interop.is_ok()
    ));
    let interop = interop.map_err(|error| error.to_string())?;
    let started = Instant::now();
    // SAFETY: monitor is a live handle returned by EnumDisplayMonitors.
    let item = unsafe { interop.CreateForMonitor::<GraphicsCaptureItem>(monitor) };
    let call_us = started.elapsed().as_micros();
    crate::diagnostics::record(&format!(
        "capture.wgc.item.create.finished display_id={id} call_us={call_us} ok={}",
        item.is_ok()
    ));
    let item = item.map_err(|error| error.to_string())?;
    let started = Instant::now();
    let size = item.Size();
    let call_us = started.elapsed().as_micros();
    crate::diagnostics::record(&format!(
        "capture.wgc.item.size.checked display_id={id} call_us={call_us} ok={}",
        size.is_ok()
    ));
    let size = size.map_err(|error| error.to_string())?;
    if size.Width != width as i32 || size.Height != height as i32 {
        return Err("Display size changed before capture; refresh displays".into());
    }
    crate::diagnostics::record(&format!("capture.wgc.item.ready display_id={id}"));
    let mut cache = GRAPHICS_DEVICE
        .lock()
        .map_err(|_| "Graphics device unavailable")?;
    let result = super::device_cache::with_cached_device(
        &mut cache,
        |cached| {
            // SAFETY: the mutex serializes use of the live cached device.
            let healthy = unsafe { cached.GetDeviceRemovedReason() }.is_ok();
            crate::diagnostics::record(if healthy {
                "capture.wgc.device.reused"
            } else {
                "capture.wgc.device.lost"
            });
            healthy
        },
        create_device,
        |cached| capture_frame(&item, size, width, height, cached),
    );
    if result.is_err() {
        crate::diagnostics::record("capture.wgc.device.invalidated");
    }
    result
}

fn capture_frame(
    item: &GraphicsCaptureItem,
    size: SizeInt32,
    width: u32,
    height: u32,
    device: &ID3D11Device,
) -> Result<RgbaImage, String> {
    // SAFETY: the caller holds GRAPHICS_DEVICE for the entire capture.
    let context = unsafe { device.GetImmediateContext() }.map_err(|error| error.to_string())?;
    crate::diagnostics::record("capture.wgc.device.winrt.begin");
    let dxgi: IDXGIDevice = device.cast().map_err(|error| error.to_string())?;
    // SAFETY: dxgi belongs to the locked device; keep its WinRT wrapper on this capture thread.
    let graphics_device: IDirect3DDevice = unsafe { CreateDirect3D11DeviceFromDXGIDevice(&dxgi) }
        .map_err(|error| error.to_string())?
        .cast()
        .map_err(|error| error.to_string())?;
    crate::diagnostics::record("capture.wgc.device.ready");
    let pool = guard(
        Direct3D11CaptureFramePool::CreateFreeThreaded(
            &graphics_device,
            DirectXPixelFormat::B8G8R8A8UIntNormalized,
            1,
            size,
        )
        .map_err(|error| error.to_string())?,
        |pool| {
            let _ = pool.Close();
        },
    );
    crate::diagnostics::record("capture.wgc.pool.ready");
    let (sender, receiver) = sync_channel(1);
    let claimed = Arc::new(AtomicBool::new(false));
    pool.FrameArrived(
        &TypedEventHandler::<Direct3D11CaptureFramePool, IInspectable>::new(move |pool, _| {
            if claimed.swap(true, Ordering::AcqRel) {
                return Ok(());
            }
            let frame = pool
                .as_ref()
                .ok_or_else(|| "Capture frame pool unavailable".to_string())
                .and_then(|pool| pool.TryGetNextFrame().map_err(|error| error.to_string()))
                .map(|frame| guard(frame, close_frame as fn(Direct3D11CaptureFrame)));
            let _ = sender.try_send(frame);
            Ok(())
        }),
    )
    .map_err(|error| error.to_string())?;
    let session = guard(
        pool.CreateCaptureSession(item)
            .map_err(|error| error.to_string())?,
        |session| {
            let _ = session.Close();
        },
    );
    let _ = session.SetIsBorderRequired(false);
    let _ = session.SetIsCursorCaptureEnabled(false);
    session.StartCapture().map_err(|error| error.to_string())?;
    crate::diagnostics::record("capture.wgc.session.started");
    let frame = receiver
        .recv_timeout(Duration::from_secs(3))
        .map_err(|_| "Timed out waiting for a screen capture frame")??;
    crate::diagnostics::record("capture.wgc.frame.ready");
    crate::diagnostics::record("capture.wgc.readback.begin");
    let surface = frame.Surface().map_err(|error| error.to_string())?;
    let access: IDirect3DDxgiInterfaceAccess = surface.cast().map_err(|error| error.to_string())?;
    // SAFETY: the capture surface exposes an ID3D11Texture2D through this interface.
    let source: ID3D11Texture2D =
        unsafe { access.GetInterface() }.map_err(|error| error.to_string())?;
    let mut description = D3D11_TEXTURE2D_DESC::default();
    // SAFETY: description points to writable storage for the texture descriptor.
    unsafe { source.GetDesc(&mut description) };
    if description.Width != width || description.Height != height {
        return Err("Display size changed during capture; refresh displays".into());
    }
    description.BindFlags = 0;
    description.MiscFlags = 0;
    description.Usage = D3D11_USAGE_STAGING;
    description.CPUAccessFlags = D3D11_CPU_ACCESS_READ.0 as u32;
    let mut staging = None;
    // SAFETY: descriptor and output pointer are valid for the device call.
    unsafe { device.CreateTexture2D(&description, None, Some(&mut staging)) }
        .map_err(|error| error.to_string())?;
    let staging = staging.ok_or("Could not create staging texture")?;
    crate::diagnostics::record("capture.wgc.staging.ready");
    let source_resource: ID3D11Resource = source.cast().map_err(|error| error.to_string())?;
    let staging_resource: ID3D11Resource = staging.cast().map_err(|error| error.to_string())?;
    let region = D3D11_BOX {
        left: 0,
        top: 0,
        right: width,
        bottom: height,
        front: 0,
        back: 1,
    };
    // SAFETY: both resources belong to the same device and region is inside the verified source.
    unsafe {
        context.CopySubresourceRegion(
            Some(&staging_resource),
            0,
            0,
            0,
            0,
            Some(&source_resource),
            0,
            Some(&region),
        )
    };
    let row_bytes = (width as usize)
        .checked_mul(4)
        .ok_or("Invalid image dimensions")?;
    let length = row_bytes
        .checked_mul(height as usize)
        .ok_or("Invalid image dimensions")?;
    let mut rgba = Vec::new();
    rgba.try_reserve_exact(length)
        .map_err(|_| "Could not allocate captured image")?;
    rgba.resize(length, 0);
    let mut mapped = D3D11_MAPPED_SUBRESOURCE::default();
    // SAFETY: the staging resource was created with CPU read access.
    unsafe {
        context.Map(
            Some(&staging_resource),
            0,
            D3D11_MAP_READ,
            0,
            Some(&mut mapped),
        )
    }
    .map_err(|error| error.to_string())?;
    crate::diagnostics::record("capture.wgc.map.ready");
    if mapped.pData.is_null() || (mapped.RowPitch as usize) < row_bytes {
        // SAFETY: Map succeeded, so this resource must be unmapped before return.
        unsafe { context.Unmap(Some(&staging_resource), 0) };
        return Err("Invalid mapped capture buffer".into());
    }
    for row in 0..height as usize {
        // SAFETY: the mapped texture contains height rows of RowPitch bytes.
        let source = unsafe {
            std::slice::from_raw_parts(
                (mapped.pData as *const u8).add(row * mapped.RowPitch as usize),
                row_bytes,
            )
        };
        rgba[row * row_bytes..(row + 1) * row_bytes].copy_from_slice(source);
    }
    // SAFETY: Map succeeded and no references into the mapped memory remain.
    unsafe { context.Unmap(Some(&staging_resource), 0) };
    for pixel in rgba.chunks_exact_mut(4) {
        pixel.swap(0, 2);
    }
    crate::diagnostics::record("capture.wgc.readback.end");
    RgbaImage::from_raw(width, height, rgba).ok_or_else(|| "Invalid captured image".into())
}
