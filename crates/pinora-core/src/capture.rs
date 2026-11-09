use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub enum CoordinateSpace {
    PhysicalPixels,
    LogicalPoints,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Display {
    pub id: u32,
    pub name: String,
    pub x: i32,
    pub y: i32,
    pub width: u32,
    pub height: u32,
    pub scale_factor: f32,
    pub primary: bool,
    pub coordinate_space: CoordinateSpace,
}

/// PNG bytes and actual raster dimensions, independent of monitor coordinate units.
pub struct CapturedImage {
    pub display_id: u32,
    pub width: u32,
    pub height: u32,
    pub png: Vec<u8>,
}

pub trait CaptureEngine {
    fn displays(&self) -> Result<Vec<Display>, String>;
    fn capture_display(&self, display_id: u32) -> Result<CapturedImage, String>;
}

/// shortcut: bound the base64 prototype to 32 MP; revisit with binary IPC and profiling.
pub fn validate_image_size(width: u32, height: u32) -> Result<(), &'static str> {
    if width == 0 || height == 0 || u64::from(width) * u64::from(height) > 32_000_000 {
        return Err("Image is empty or exceeds the prototype's 32 megapixel limit");
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn bounds_image_memory_without_integer_overflow() {
        assert!(validate_image_size(8000, 4000).is_ok());
        assert!(validate_image_size(8000, 4001).is_err());
        assert!(validate_image_size(0, 1).is_err());
        assert!(validate_image_size(u32::MAX, u32::MAX).is_err());
    }
}
