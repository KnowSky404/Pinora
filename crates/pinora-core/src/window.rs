use crate::capture::CapturedImage;

pub trait PreviewWindow {
    fn set_on_top(&self, on_top: bool) -> Result<(), String>;
}

/// Separate image windows, drag/zoom/opacity are not implemented yet.
pub trait PinWindowManager {
    type WindowId;
    fn pin(&self, image: &CapturedImage) -> Result<Self::WindowId, String>;
    fn close(&self, id: &Self::WindowId) -> Result<(), String>;
}
