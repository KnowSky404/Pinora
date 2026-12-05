//! Platform-independent contracts; no WebView, OS APIs, network or GUI needed.
pub mod annotation;
pub mod annotation_preferences;
pub mod barcode;
pub mod capture;
pub mod composition;
pub mod config;
pub mod geometry;
pub mod image_import;
pub mod image_transform;
pub mod ocr;
pub mod output;
pub mod recent;
pub mod scroll_capture;
pub mod selection;
pub mod shortcut;
pub mod window;
fn is_true(value: &bool) -> bool {
    *value
}
