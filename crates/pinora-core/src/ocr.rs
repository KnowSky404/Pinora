use serde::{Deserialize, Serialize};

use crate::geometry::PixelRect;

#[derive(Debug, Default, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum OcrEngineKind {
    #[default]
    Native,
    Local,
    Remote,
}

#[derive(Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct TextFragment {
    pub text: String,
    pub bounds: PixelRect,
    /// None when unavailable; engines must normalize available scores to 0..=1.
    pub confidence: Option<f32>,
    pub language: Option<String>,
}

#[derive(Debug, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct OcrResult {
    pub text: String,
    pub fragments: Vec<TextFragment>,
    pub language: Option<String>,
}

/// Contract only. No engines or network client are installed in this iteration.
/// Remote implementations must check Settings and per-request consent before I/O.
pub trait OcrEngine {
    fn kind(&self) -> OcrEngineKind;
    fn recognize(&self, png: &[u8]) -> Result<OcrResult, String>;
}
