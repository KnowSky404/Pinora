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

/// Platform adapters provide recognition while keeping I/O outside the core.
/// Remote implementations must check Settings and per-request consent before I/O.
pub trait OcrEngine {
    fn kind(&self) -> OcrEngineKind;
    fn recognize(&self, png: &[u8]) -> Result<OcrResult, String>;
}

/// Windows OCR separates individual Han characters with spaces.
pub fn normalize_windows_line(line: &str) -> String {
    fn is_han_or_cjk_punctuation(ch: char) -> bool {
        matches!(
            ch,
            '\u{3400}'..='\u{9fff}'
                | '\u{f900}'..='\u{faff}'
                | '\u{20000}'..='\u{2fa1f}'
                | '\u{30000}'..='\u{323af}'
                | '、' | '。' | '，' | '．' | '！' | '？' | '；' | '：'
                | '「' | '」' | '『' | '』' | '《' | '》' | '（' | '）'
        )
    }

    let line = line.trim();
    let mut text = String::with_capacity(line.len());
    let mut gap = None;
    let mut previous = false;
    for (index, ch) in line.char_indices() {
        if ch.is_whitespace() {
            gap.get_or_insert(index);
            continue;
        }
        let next = is_han_or_cjk_punctuation(ch);
        if let Some(start) = gap.take() {
            if !(previous && next) {
                text.push_str(&line[start..index]);
            }
        }
        text.push(ch);
        previous = next;
    }
    text
}

pub const MAX_OCR_TEXT_BYTES: usize = 256 * 1024;
pub fn validate_dimensions(width: u32, height: u32) -> Result<(), String> {
    if width == 0
        || height == 0
        || width > 8192
        || height > 8192
        || u64::from(width) * u64::from(height) > 16 * 1024 * 1024
    {
        return Err("识别图片过大，请分块截图（最长边 8192 像素、最多 1600 万像素）。".into());
    }
    Ok(())
}

pub fn pixel_bounds(rect: [f64; 4], width: u32, height: u32) -> Option<PixelRect> {
    if !rect.iter().all(|n| n.is_finite()) || rect[2] <= 0.0 || rect[3] <= 0.0 {
        return None;
    }
    let left = rect[0].floor().clamp(0.0, f64::from(width)) as u32;
    let top = rect[1].floor().clamp(0.0, f64::from(height)) as u32;
    let right = (rect[0] + rect[2]).ceil().clamp(0.0, f64::from(width)) as u32;
    let bottom = (rect[1] + rect[3]).ceil().clamp(0.0, f64::from(height)) as u32;
    (right > left && bottom > top).then_some(PixelRect {
        x: left,
        y: top,
        width: right.saturating_sub(left),
        height: bottom.saturating_sub(top),
    })
}

impl OcrResult {
    pub fn validate(&self, width: u32, height: u32) -> Result<(), String> {
        if self.text.len() > MAX_OCR_TEXT_BYTES
            || self.fragments.len() > 4096
            || self.fragments.iter().any(|fragment| {
                fragment.text.len() > MAX_OCR_TEXT_BYTES
                    || !fragment.bounds.fits(width, height)
                    || fragment
                        .confidence
                        .is_some_and(|n| !n.is_finite() || !(0.0..=1.0).contains(&n))
            })
        {
            return Err("识别结果超出限制，请缩小区域重试。".into());
        }
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn trims_han_character_gaps_without_joining_mixed_script_words() {
        assert_eq!(
            normalize_windows_line("  截  图 𠀀　格 式 ， JPEG  or PNG  "),
            "截图𠀀格式， JPEG  or PNG"
        );
        assert_eq!(normalize_windows_line("OCR 2.0  中 文"), "OCR 2.0  中文");
        assert!(normalize_windows_line("  ").is_empty());
    }

    #[test]
    fn rejects_oversized_inputs_and_clips_fractional_native_boxes() {
        assert!(validate_dimensions(8192, 8192).is_err());
        assert!(validate_dimensions(1000, 2000).is_ok());
        assert!(validate_dimensions(0, 1).is_err());
        assert_eq!(
            pixel_bounds([-1.2, 2.3, 6.5, 10.0], 10, 10),
            Some(PixelRect {
                x: 0,
                y: 2,
                width: 6,
                height: 8
            })
        );
        assert!(pixel_bounds([f64::NAN, 0.0, 1.0, 1.0], 10, 10).is_none());
        assert!(pixel_bounds([30.0, 0.0, 1.0, 1.0], 10, 10).is_none());
        let result = OcrResult {
            text: "ok".into(),
            fragments: vec![TextFragment {
                text: "ok".into(),
                bounds: PixelRect {
                    x: 0,
                    y: 0,
                    width: 1,
                    height: 1,
                },
                confidence: Some(2.0),
                language: None,
            }],
            language: None,
        };
        assert!(result.validate(10, 10).is_err());
    }
}
