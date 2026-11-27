use serde::{Deserialize, Serialize};

use crate::annotation::{FontStyle, StepStyle};

#[derive(Clone, Copy, Debug, Default, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub enum AnnotationMenu {
    #[default]
    Shape,
    Text,
    Step,
    Redact,
    None,
}

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase")]
pub enum AnnotationShape {
    Line,
    Arrow,
    Rectangle,
    Ellipse,
}

#[derive(Clone, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase", default, deny_unknown_fields)]
pub struct AnnotationPreferences {
    pub default_menu: AnnotationMenu,
    shape: AnnotationShape,
    shape_color: String,
    line_width: u8,
    text_color: String,
    font_family: String,
    font_size: u16,
    font_style: FontStyle,
    step_color: String,
    step_font_family: String,
    step_font_size: u16,
    #[serde(skip_serializing_if = "is_normal_font_style")]
    pub(crate) step_font_style: FontStyle,
    step_style: StepStyle,
}

// Older previews reject unknown preference keys.
fn is_normal_font_style(style: &FontStyle) -> bool {
    *style == FontStyle::Normal
}

impl Default for AnnotationPreferences {
    fn default() -> Self {
        Self {
            default_menu: AnnotationMenu::Shape,
            shape: AnnotationShape::Arrow,
            shape_color: "#ed3434".into(),
            line_width: 3,
            text_color: "#ed3434".into(),
            font_family: "Microsoft YaHei".into(),
            font_size: 24,
            font_style: FontStyle::default(),
            step_color: "#ed3434".into(),
            step_font_family: "Microsoft YaHei".into(),
            step_font_size: 24,
            step_font_style: FontStyle::default(),
            step_style: StepStyle::default(),
        }
    }
}

#[derive(Debug, Deserialize)]
#[serde(rename_all = "camelCase")]
pub enum AnnotationPreferenceUpdate {
    Shape(AnnotationShape),
    ShapeColor(String),
    LineWidth(u8),
    TextColor(String),
    FontFamily(String),
    FontSize(u16),
    FontStyle(FontStyle),
    StepColor(String),
    StepFontFamily(String),
    StepFontSize(u16),
    StepFontStyle(FontStyle),
    StepStyle(StepStyle),
}

pub(crate) fn valid_hex_color(color: &str) -> bool {
    color.len() == 7
        && color.starts_with('#')
        && color.as_bytes()[1..].iter().all(u8::is_ascii_hexdigit)
}

impl AnnotationPreferences {
    pub fn validate(&self) -> Result<(), &'static str> {
        if ![&self.shape_color, &self.text_color, &self.step_color]
            .into_iter()
            .all(|color| valid_hex_color(color))
        {
            return Err("标注颜色必须使用六位十六进制色值。");
        }
        if !(1..=64).contains(&self.line_width)
            || !(8..=256).contains(&self.font_size)
            || !(8..=256).contains(&self.step_font_size)
        {
            return Err("标注线宽必须为 1–64，字号必须为 8–256。");
        }
        for font in [&self.font_family, &self.step_font_family] {
            if !matches!(
                font.as_str(),
                "Microsoft YaHei" | "Arial" | "SimSun" | "sans-serif" | "serif" | "monospace"
            ) {
                return Err("标注字体不受支持。");
            }
        }
        Ok(())
    }

    pub fn apply(&mut self, update: AnnotationPreferenceUpdate) {
        match update {
            AnnotationPreferenceUpdate::Shape(value) => self.shape = value,
            AnnotationPreferenceUpdate::ShapeColor(value) => self.shape_color = value,
            AnnotationPreferenceUpdate::LineWidth(value) => self.line_width = value,
            AnnotationPreferenceUpdate::TextColor(value) => self.text_color = value,
            AnnotationPreferenceUpdate::FontFamily(value) => self.font_family = value,
            AnnotationPreferenceUpdate::FontSize(value) => self.font_size = value,
            AnnotationPreferenceUpdate::FontStyle(value) => self.font_style = value,
            AnnotationPreferenceUpdate::StepColor(value) => self.step_color = value,
            AnnotationPreferenceUpdate::StepFontFamily(value) => self.step_font_family = value,
            AnnotationPreferenceUpdate::StepFontSize(value) => self.step_font_size = value,
            AnnotationPreferenceUpdate::StepFontStyle(value) => self.step_font_style = value,
            AnnotationPreferenceUpdate::StepStyle(value) => self.step_style = value,
        }
    }
}
