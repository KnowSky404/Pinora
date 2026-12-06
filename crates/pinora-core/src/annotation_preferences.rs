use std::{collections::BTreeMap, ops::RangeInclusive};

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

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq, PartialOrd, Ord)]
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

#[derive(Clone, Debug, Default, Deserialize, Serialize, PartialEq, Eq)]
#[serde(try_from = "BTreeMap<AnnotationShape, String>")]
pub struct AnnotationShapeColors(BTreeMap<AnnotationShape, String>);

impl AnnotationShapeColors {
    fn is_empty(&self) -> bool {
        self.0.is_empty()
    }
}

impl TryFrom<BTreeMap<AnnotationShape, String>> for AnnotationShapeColors {
    type Error = &'static str;

    fn try_from(colors: BTreeMap<AnnotationShape, String>) -> Result<Self, Self::Error> {
        if !colors.keys().all(|shape| match shape {
            AnnotationShape::Line
            | AnnotationShape::Arrow
            | AnnotationShape::ReverseArrow
            | AnnotationShape::DoubleArrow
            | AnnotationShape::Rectangle
            | AnnotationShape::RoundedRectangle
            | AnnotationShape::Ellipse
            | AnnotationShape::Pencil
            | AnnotationShape::Highlighter
            | AnnotationShape::Polyline => true,
            AnnotationShape::Magnify => false,
        }) {
            return Err("此标注工具不支持独立颜色。");
        }
        if !colors.values().all(|color| valid_hex_color(color)) {
            return Err("标注颜色必须使用六位十六进制色值。");
        }
        Ok(Self(colors))
    }
}

const STOCK_PALETTE_SIZE: usize = 8;
const DEFAULT_PALETTE_ORDER: [u8; STOCK_PALETTE_SIZE] = [0, 1, 2, 3, 4, 5, 6, 7];

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq, Eq)]
#[serde(try_from = "[u8; STOCK_PALETTE_SIZE]")]
pub struct AnnotationPaletteOrder([u8; STOCK_PALETTE_SIZE]);

impl AnnotationPaletteOrder {
    fn is_default(&self) -> bool {
        *self == Self::default()
    }
}

impl Default for AnnotationPaletteOrder {
    fn default() -> Self {
        Self(DEFAULT_PALETTE_ORDER)
    }
}

impl TryFrom<[u8; STOCK_PALETTE_SIZE]> for AnnotationPaletteOrder {
    type Error = &'static str;

    fn try_from(order: [u8; STOCK_PALETTE_SIZE]) -> Result<Self, Self::Error> {
        let mut sorted = order;
        sorted.sort_unstable();
        if sorted != DEFAULT_PALETTE_ORDER {
            return Err("调色板顺序必须包含 0 到 7 的每个索引各一次。");
        }
        Ok(Self(order))
    }
}

const MAX_PEN_WIDTHS: usize = 5;
const ANNOTATION_LINE_WIDTHS: RangeInclusive<u8> = 1..=64;

#[derive(Clone, Debug, Default, Deserialize, Serialize, PartialEq, Eq)]
#[serde(try_from = "Vec<u8>")]
pub struct AnnotationPenWidths(Vec<u8>);

impl AnnotationPenWidths {
    fn is_empty(&self) -> bool {
        self.0.is_empty()
    }
}

impl TryFrom<Vec<u8>> for AnnotationPenWidths {
    type Error = &'static str;

    fn try_from(widths: Vec<u8>) -> Result<Self, Self::Error> {
        if widths.len() > MAX_PEN_WIDTHS
            || !widths
                .iter()
                .all(|width| ANNOTATION_LINE_WIDTHS.contains(width))
        {
            return Err("常用线宽最多设置 5 个，每个为 1–64 的整数。");
        }
        Ok(Self(widths))
    }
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
    #[serde(skip_serializing_if = "AnnotationShapeColors::is_empty")]
    shape_colors: AnnotationShapeColors,
    #[serde(skip_serializing_if = "AnnotationPaletteOrder::is_default")]
    palette_order: AnnotationPaletteOrder,
    line_width: u8,
    #[serde(skip_serializing_if = "AnnotationPenWidths::is_empty")]
    pen_widths: AnnotationPenWidths,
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
            shape_colors: AnnotationShapeColors::default(),
            palette_order: AnnotationPaletteOrder::default(),
            line_width: 3,
            pen_widths: AnnotationPenWidths::default(),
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
    ShapeColors(AnnotationShapeColors),
    PaletteOrder(AnnotationPaletteOrder),
    LineWidth(u8),
    PenWidths(AnnotationPenWidths),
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
        if !ANNOTATION_LINE_WIDTHS.contains(&self.line_width)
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
            AnnotationPreferenceUpdate::ShapeColors(value) => self.shape_colors.0.extend(value.0),
            AnnotationPreferenceUpdate::PaletteOrder(value) => self.palette_order = value,
            AnnotationPreferenceUpdate::LineWidth(value) => self.line_width = value,
            AnnotationPreferenceUpdate::PenWidths(value) => self.pen_widths = value,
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
    fn stock_palette_order_persists_a_permutation_and_omits_the_identity_on_reset() {
        use crate::config::AnnotationPreferencesStore;
        use std::fs;

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        fs::write(
            &path,
            br##"{"shape":"ellipse","lineWidth":9,"shapeColor":"#28163a"}"##,
        )
        .unwrap();
        let (mut store, mut preferences) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        assert_eq!(preferences.palette_order, AnnotationPaletteOrder::default());
        assert!(to_value(&preferences)
            .unwrap()
            .get("paletteOrder")
            .is_none());
        let legacy = preferences.clone();

        let order = [7, 5, 3, 1, 6, 4, 2, 0];
        let update = serde_json::from_value(json!({"paletteOrder": order})).unwrap();
        preferences.apply(update);
        store.save(&preferences).unwrap();
        let (_, saved) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        assert_eq!(saved, preferences);
        let encoded: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(encoded["paletteOrder"], json!(order));
        assert_eq!(encoded["shapeColor"], "#28163a");

        let reset = serde_json::from_value(json!({"paletteOrder": DEFAULT_PALETTE_ORDER})).unwrap();
        preferences.apply(reset);
        store.save(&preferences).unwrap();
        let (_, restored) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        assert_eq!(restored, legacy);
        let encoded: serde_json::Value = serde_json::from_slice(&fs::read(path).unwrap()).unwrap();
        assert!(encoded.get("paletteOrder").is_none());
        assert_eq!(encoded["lineWidth"], 9);
    }

    #[test]
    fn malformed_palette_orders_are_rejected_in_updates_and_saved_files() {
        use crate::config::AnnotationPreferencesStore;
        use std::fs;

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        for order in [
            json!([0, 1, 2, 3, 4, 5, 6]),
            json!([0, 1, 2, 3, 4, 5, 6, 7, 8]),
            json!([0, 1, 2, 3, 4, 5, 6, 6]),
            json!([0, 1, 2, 3, 4, 5, 6, 8]),
            json!([-1, 1, 2, 3, 4, 5, 6, 7]),
            json!([0, 1.5, 2, 3, 4, 5, 6, 7]),
            json!([0, "1", 2, 3, 4, 5, 6, 7]),
            serde_json::Value::Null,
        ] {
            let invalid = json!({"paletteOrder": order});
            assert!(serde_json::from_value::<AnnotationPreferenceUpdate>(invalid.clone()).is_err());
            let bytes = serde_json::to_vec(&invalid).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(AnnotationPreferencesStore::load(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
    }

    #[test]
    fn shape_colors_merge_persist_and_restore_legacy_preferences() {
        use crate::config::AnnotationPreferencesStore;
        use std::fs;

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        fs::write(&path, br##"{"shapeColor":"#28163a","lineWidth":9}"##).unwrap();
        let (mut store, mut preferences) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        let legacy = preferences.clone();
        assert!(to_value(&preferences).unwrap().get("shapeColors").is_none());

        for colors in [
            json!({"arrow": "#aabbcc", "pencil": "#112233"}),
            json!({"pencil": "#a0302A", "ellipse": "#778899"}),
            json!({}),
        ] {
            preferences.apply(serde_json::from_value(json!({"shapeColors": colors})).unwrap());
            store.save(&preferences).unwrap();
            let (_, saved) = AnnotationPreferencesStore::load(path.clone()).unwrap();
            assert_eq!(saved, preferences);
        }
        let encoded: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert_eq!(
            encoded["shapeColors"],
            json!({"arrow": "#aabbcc", "pencil": "#a0302A", "ellipse": "#778899"}),
        );
        assert_eq!(encoded["shapeColor"], "#28163a");
        assert_eq!(encoded["lineWidth"], 9);

        let mut empty_map = to_value(&legacy).unwrap();
        empty_map["shapeColors"] = json!({});
        let restored: AnnotationPreferences = serde_json::from_value(empty_map).unwrap();
        assert_eq!(restored, legacy);
        store.save(&restored).unwrap();
        let encoded: serde_json::Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
        assert!(encoded.get("shapeColors").is_none());
        assert_eq!(AnnotationPreferencesStore::load(path).unwrap().1, legacy);
    }

    #[test]
    fn malformed_shape_colors_are_rejected_in_updates_and_saved_files() {
        use crate::config::AnnotationPreferencesStore;
        use std::fs;

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        for colors in [
            json!({"magnify": "#112233", "pencil": "#aabbcc"}),
            json!({"eraser": "#112233"}),
            json!({"mosaic": "#112233"}),
            json!({"blur": "#112233"}),
            json!({"text": "#112233"}),
            json!({"step": "#112233"}),
            json!({"reverse_arrow": "#112233"}),
            json!({"arrow": "#123"}),
            json!({"arrow": "#12345678"}),
            json!({"arrow": "#123456 "}),
            json!({"arrow": "#12345g"}),
            json!({"arrow": 123456}),
            json!({"arrow": null}),
            json!([{"arrow": "#112233"}]),
            serde_json::Value::Null,
        ] {
            let invalid = json!({"shapeColors": colors});
            assert!(serde_json::from_value::<AnnotationPreferenceUpdate>(invalid.clone()).is_err());
            let bytes = serde_json::to_vec(&invalid).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(AnnotationPreferencesStore::load(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
    }

    #[test]
    fn pen_widths_replace_the_list_and_omit_empty_preferences() {
        use crate::config::AnnotationPreferencesStore;
        use std::fs;

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        fs::write(
            &path,
            br##"{"shape":"ellipse","lineWidth":9,"shapeColor":"#28163a"}"##,
        )
        .unwrap();
        let (mut store, mut preferences) = AnnotationPreferencesStore::load(path.clone()).unwrap();
        let legacy = preferences.clone();
        let values = to_value(&legacy).unwrap();
        assert!(values.get("penWidths").is_none());

        for widths in [json!([64, 3, 1, 3, 12]), json!([9, 5]), json!([])] {
            preferences.apply(serde_json::from_value(json!({"penWidths": widths})).unwrap());
            store.save(&preferences).unwrap();
            let (_, saved) = AnnotationPreferencesStore::load(path.clone()).unwrap();
            assert_eq!(saved, preferences);
            let mut expected = values.clone();
            if widths != json!([]) {
                expected["penWidths"] = widths;
            }
            let encoded: serde_json::Value =
                serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
            assert_eq!(encoded, expected);
        }
        assert_eq!(preferences, legacy);

        let mut explicit_empty = values;
        explicit_empty["penWidths"] = json!([]);
        assert_eq!(
            serde_json::from_value::<AnnotationPreferences>(explicit_empty).unwrap(),
            legacy
        );
    }

    #[test]
    fn malformed_pen_widths_are_rejected_in_updates_and_saved_files() {
        use crate::config::AnnotationPreferencesStore;
        use std::fs;

        let directory = tempfile::tempdir().unwrap();
        let path = directory.path().join("annotation-preferences.json");
        for widths in [
            json!([1, 2, 3, 4, 5, 6]),
            json!([0]),
            json!([65]),
            json!([256]),
            json!([-1]),
            json!([3.5]),
            json!(["3"]),
            json!([true]),
            json!([null]),
            json!({"1": 3}),
            json!(3),
            serde_json::Value::Null,
        ] {
            let invalid = json!({"penWidths": widths});
            assert!(serde_json::from_value::<AnnotationPreferenceUpdate>(invalid.clone()).is_err());
            let bytes = serde_json::to_vec(&invalid).unwrap();
            fs::write(&path, &bytes).unwrap();
            assert!(AnnotationPreferencesStore::load(path.clone()).is_err());
            assert_eq!(fs::read(&path).unwrap(), bytes);
        }
    }

    #[test]
    fn selection_handoff_preserves_validated_annotation_patches() {
        use crate::selection::{Selection, SelectionHistory, SelectionRefresh};

        let order = [4, 5, 6, 7, 0, 1, 2, 3];
        let widths = [64, 1, 6, 3, 6];
        let colors = json!({
            "line": "#000001",
            "arrow": "#000002",
            "reverseArrow": "#000003",
            "doubleArrow": "#000004",
            "rectangle": "#000005",
            "roundedRectangle": "#000006",
            "ellipse": "#000007",
            "pencil": "#000008",
            "highlighter": "#000009",
            "polyline": "#00000a",
        });
        let updates = json!([
            {"shape": "ellipse"},
            {"shapeColor": "#102030"},
            {"shapeColors": colors},
            {"paletteOrder": order},
            {"lineWidth": 4},
            {"penWidths": widths},
            {"lineStyle": "dotted"},
            {"textColor": "#405060"},
            {"fontFamily": "Arial"},
            {"fontSize": 19},
            {"fontStyle": "bold"},
            {"textAppearance": {"background": "#ffff00"}},
            {"stepColor": "#708090"},
            {"stepFontFamily": "Arial"},
            {"stepFontSize": 42},
            {"stepFontStyle": "italic"},
            {"stepStyle": "roman"},
        ]);
        let selection: Selection = serde_json::from_value(json!({
            "start": {"x": 0, "y": 0},
            "end": {"x": 1, "y": 1},
            "annotationUpdates": updates,
        }))
        .unwrap();
        let refresh: SelectionRefresh = serde_json::from_value(json!({
            "annotationUpdates": updates,
        }))
        .unwrap();
        let history: SelectionHistory = serde_json::from_value(json!({
            "action": "show",
            "annotationUpdates": updates,
        }))
        .unwrap();

        for updates in [
            selection.annotation_updates,
            refresh.annotation_updates,
            history.annotation_updates,
        ] {
            assert_eq!(updates.len(), 17);
            let mut preferences = AnnotationPreferences::default();
            for update in updates {
                preferences.apply(update);
                preferences.validate().unwrap();
            }
            let encoded = to_value(preferences).unwrap();
            assert_eq!(encoded["paletteOrder"], json!(order));
            assert_eq!(encoded["shape"], "ellipse");
            assert_eq!(encoded["shapeColors"], colors);
            assert_eq!(encoded["penWidths"], json!(widths));
            assert_eq!(encoded["lineWidth"], 4);
            assert_eq!(encoded["stepFontStyle"], "italic");
        }
        assert!(serde_json::from_value::<Selection>(json!({
            "start": {"x": 0, "y": 0},
            "end": {"x": 1, "y": 1},
            "annotationUpdates": [{"paletteOrder": [0, 1, 2, 3, 4, 5, 6, 6]}],
        }))
        .is_err());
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
