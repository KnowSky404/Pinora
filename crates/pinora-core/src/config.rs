use serde::{Deserialize, Serialize};

use crate::ocr::OcrEngineKind;

/// In-memory defaults only; persistence and engine implementations are future work.
#[derive(Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct Settings {
    pub ocr_engine: OcrEngineKind,
    pub remote_ocr_enabled: bool,
}

impl Settings {
    pub fn validate(&self) -> Result<(), &'static str> {
        if self.ocr_engine == OcrEngineKind::Remote && !self.remote_ocr_enabled {
            return Err("Remote OCR requires explicit user opt-in");
        }
        Ok(())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn remote_ocr_is_off_and_requires_opt_in() {
        let mut settings = Settings::default();
        assert_eq!(settings.ocr_engine, OcrEngineKind::Native);
        assert!(!settings.remote_ocr_enabled);
        assert!(settings.validate().is_ok());
        settings.ocr_engine = OcrEngineKind::Remote;
        assert!(settings.validate().is_err());
        settings.remote_ocr_enabled = true;
        assert!(settings.validate().is_ok());
    }
}
