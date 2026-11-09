//! Editing boundary only; no annotation tools are implemented yet.
use crate::capture::CapturedImage;

pub trait AnnotationEngine {
    fn render(&self, original: &CapturedImage) -> Result<CapturedImage, String>;
    fn undo(&mut self) -> bool;
    fn redo(&mut self) -> bool;
}
