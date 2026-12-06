use serde::{Deserialize, Serialize};

use crate::annotation::{FontStyle, LineStyle, StepStyle, TextAppearance};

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
    ReverseArrow,
    DoubleArrow,
    Rectangle,
    RoundedRectangle,
    Ellipse,
    Magnify,
    Pencil,
    Highlighter,
    Polyline,
}

#[derive(Clone, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase", default, deny_unknown_fields)]
pub struct AnnotationPreferences {
    pub default_menu: AnnotationMenu,
    // Populated from Settings for editor IPC. The style store uses the default.
    #[serde(skip_deserializing, skip_serializing_if = "crate::is_true")]
    pub step_auto_text: bool,
    shape: AnnotationShape,
    shape_color: String,
    line_width: u8,
    #[serde(skip_serializing_if = "LineStyle::is_solid")]
    line_style: LineStyle,
    text_color: String,
    font_family: String,
    font_size: u16,
    font_style: FontStyle,
    #[serde(skip_serializing_if = "TextAppearance::is_empty")]
    text_appearance: TextAppearance,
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
            step_auto_text: true,
            shape: AnnotationShape::Arrow,
            shape_color: "#ed3434".into(),
            line_width: 3,
            line_style: LineStyle::default(),
            text_color: "#ed3434".into(),
            font_family: "Microsoft YaHei".into(),
            font_size: 24,
            font_style: FontStyle::default(),
            text_appearance: TextAppearance::default(),
            step_color: "#ed3434".into(),
            step_font_family: "Microsoft YaHei".into(),
            step_font_size: 24,
            step_font_style: FontStyle::default(),
            step_style: StepStyle::default(),
        }
    }
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum AnnotationPreferenceUpdate {
    Shape(AnnotationShape),
    ShapeColor(String),
    LineWidth(u8),
    LineStyle(LineStyle),
    TextColor(String),
    FontFamily(String),
    FontSize(u16),
    FontStyle(FontStyle),
    TextAppearance(TextAppearance),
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
        if !self.text_appearance.valid() {
            return Err("标注文字底色、描边颜色或描边宽度无效。");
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
            AnnotationPreferenceUpdate::LineStyle(value) => self.line_style = value,
            AnnotationPreferenceUpdate::TextColor(value) => self.text_color = value,
            AnnotationPreferenceUpdate::FontFamily(value) => self.font_family = value,
            AnnotationPreferenceUpdate::FontSize(value) => self.font_size = value,
            AnnotationPreferenceUpdate::FontStyle(value) => self.font_style = value,
            AnnotationPreferenceUpdate::TextAppearance(value) => self.text_appearance = value,
            AnnotationPreferenceUpdate::StepColor(value) => self.step_color = value,
            AnnotationPreferenceUpdate::StepFontFamily(value) => self.step_font_family = value,
            AnnotationPreferenceUpdate::StepFontSize(value) => self.step_font_size = value,
            AnnotationPreferenceUpdate::StepFontStyle(value) => self.step_font_style = value,
            AnnotationPreferenceUpdate::StepStyle(value) => self.step_style = value,
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::{json, to_value};

    #[test]
    fn reverse_arrow_can_be_remembered_as_the_current_shape() {
        let mut preferences = AnnotationPreferences::default();
        assert_eq!(preferences.shape, AnnotationShape::Arrow);
        let update = serde_json::from_value(json!({ "shape": "reverseArrow" })).unwrap();
        preferences.apply(update);
        preferences.validate().unwrap();
        let encoded = to_value(preferences.clone()).unwrap();
        assert_eq!(encoded["shape"], "reverseArrow");
        assert_eq!(
            serde_json::from_value::<AnnotationPreferences>(encoded).unwrap(),
            preferences
        );
    }

    #[test]
    fn remembers_magnify_as_a_shape_without_a_magnification_preference() {
        use crate::config::AnnotationPreferencesStore;

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        let (mut store, mut preferences) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        assert_eq!(preferences.shape, AnnotationShape::Arrow);

        let update = serde_json::from_value(json!({"shape": "magnify"})).unwrap();
        preferences.apply(update);
        store.save(&preferences).unwrap();
        let (_, persisted) = AnnotationPreferencesStore::load(path).unwrap();
        assert_eq!(persisted.shape, AnnotationShape::Magnify);
        let encoded = to_value(persisted).unwrap();
        assert_eq!(encoded["shape"], "magnify");
        assert!(encoded.get("magnification").is_none());
        assert!(
            serde_json::from_value::<AnnotationPreferenceUpdate>(json!({"magnification": 3}))
                .is_err()
        );
    }

    #[test]
    fn text_appearance_can_be_saved_and_cleared_without_changing_legacy_defaults() {
        let mut preferences: AnnotationPreferences = serde_json::from_value(json!({})).unwrap();
        assert!(to_value(&preferences)
            .unwrap()
            .get("textAppearance")
            .is_none());
        let appearance = json!({ "outline": { "color": "#000000", "width": 12 } });
        preferences.apply(serde_json::from_value(json!({ "textAppearance": appearance })).unwrap());
        preferences.validate().unwrap();
        let persisted = to_value(&preferences).unwrap();
        assert_eq!(persisted["textAppearance"], appearance);
        assert_eq!(
            serde_json::from_value::<AnnotationPreferences>(persisted).unwrap(),
            preferences
        );

        preferences.apply(serde_json::from_value(json!({ "textAppearance": {} })).unwrap());
        assert!(preferences.text_appearance.is_empty());
        assert!(to_value(&preferences)
            .unwrap()
            .get("textAppearance")
            .is_none());
    }

    #[test]
    fn round_trips_patterned_lines_and_defaults_legacy_preferences_to_solid() {
        let mut preferences: AnnotationPreferences = serde_json::from_value(json!({})).unwrap();
        assert_eq!(preferences.line_style, LineStyle::Solid);
        assert!(to_value(&preferences).unwrap().get("lineStyle").is_none());

        for value in ["dashed", "dotted"] {
            let update = serde_json::from_value(json!({ "lineStyle": value })).unwrap();
            preferences.apply(update);
            preferences.validate().unwrap();
            let persisted = to_value(&preferences).unwrap();
            assert_eq!(persisted["lineStyle"], value);
            assert_eq!(
                serde_json::from_value::<AnnotationPreferences>(persisted).unwrap(),
                preferences
            );
        }
        assert!(serde_json::from_value::<AnnotationPreferenceUpdate>(
            json!({ "lineStyle": "unknown" })
        )
        .is_err());
    }
}
