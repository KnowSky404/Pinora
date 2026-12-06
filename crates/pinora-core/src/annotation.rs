//! Validate full-resolution annotation output before replacing the current preview.
use crate::{
    annotation_preferences::valid_hex_color, capture::CapturedImage,
    output::decode_preview_reserved,
};

pub trait AnnotationEngine {
    fn render(&self, original: &CapturedImage) -> Result<CapturedImage, String>;
    fn undo(&mut self) -> bool;
    fn redo(&mut self) -> bool;
}

pub fn validated_png(
    original: &CapturedImage,
    png: Vec<u8>,
    retained_bytes: u64,
) -> Result<CapturedImage, String> {
    if !png.starts_with(b"\x89PNG\r\n\x1a\n") {
        return Err("标注结果必须为无损 PNG。".into());
    }
    decode_preview_reserved(
        &png,
        png.capacity(),
        original.width,
        original.height,
        false,
        retained_bytes,
    )?;
    Ok(CapturedImage {
        source: original.source,
        width: original.width,
        height: original.height,
        png,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{
        capture::CaptureSource, composition::MAX_SESSION_BYTES, output::encode_preview_png,
    };

    fn image(width: u32, height: u32, rgba: &[u8]) -> CapturedImage {
        CapturedImage {
            source: CaptureSource::Region,
            width,
            height,
            png: encode_preview_png(rgba, width, height, 0).unwrap(),
        }
    }

    #[test]
    fn keeps_full_resolution_pixels_and_source() {
        let original = image(2, 1, &[1, 2, 3, 255, 4, 5, 6, 255]);
        let edited = image(2, 1, &[1, 2, 3, 255, 200, 20, 30, 255]);
        let expected = edited.png.clone();
        let result = validated_png(&original, edited.png, 0).unwrap();
        assert_eq!((result.width, result.height), (2, 1));
        assert!(matches!(result.source, CaptureSource::Region));
        assert_eq!(result.png, expected);
        let (rgba, _) =
            decode_preview_reserved(&result.png, result.png.capacity(), 2, 1, false, 0).unwrap();
        assert_eq!(rgba, [1, 2, 3, 255, 200, 20, 30, 255]);
    }

    #[test]
    fn rejects_resized_corrupt_and_over_budget_edits_without_changing_original() {
        let original = image(2, 1, &[1, 2, 3, 255, 4, 5, 6, 255]);
        let bytes = original.png.clone();
        assert!(validated_png(&original, image(1, 1, &[1, 2, 3, 255]).png, 0).is_err());
        assert!(validated_png(&original, b"\x89PNG\r\n\x1a\ninvalid".to_vec(), 0).is_err());
        assert!(validated_png(&original, b"not a PNG".to_vec(), 0).is_err());
        assert!(validated_png(&original, bytes.clone(), MAX_SESSION_BYTES).is_err());
        assert_eq!(original.png, bytes);
    }
}

#[derive(Clone, Debug, serde::Deserialize, serde::Serialize)]
#[serde(deny_unknown_fields)]
pub struct AnnotationDocument {
    pub operations: Vec<Annotation>,
}

#[derive(Clone, Debug, serde::Deserialize, serde::Serialize)]
#[serde(rename_all = "camelCase", deny_unknown_fields)]
pub struct Annotation {
    tool: String,
    start: AnnotationPoint,
    end: AnnotationPoint,
    color: String,
    line_width: f64,
    #[serde(default, skip_serializing_if = "LineStyle::is_solid")]
    line_style: LineStyle,
    font_family: String,
    font_size: f64,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    font_style: Option<FontStyle>,
    #[serde(default, skip_serializing_if = "TextAppearance::is_empty")]
    text_appearance: TextAppearance,
    #[serde(
        default,
        deserialize_with = "deserialize_present",
        skip_serializing_if = "Option::is_none"
    )]
    rotation: Option<i16>,
    text: String,
    block_size: f64,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    mask_shape: Option<MaskShape>,
    #[serde(
        default,
        deserialize_with = "deserialize_present",
        skip_serializing_if = "Option::is_none"
    )]
    magnification: Option<u8>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    step_number: Option<u16>,
    #[serde(
        default,
        deserialize_with = "deserialize_present",
        skip_serializing_if = "is_default_step_series"
    )]
    step_series: Option<u8>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    step_style: Option<StepStyle>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    points: Option<Vec<AnnotationPoint>>,
}

fn deserialize_present<'de, D, T>(deserializer: D) -> Result<Option<T>, D::Error>
where
    D: serde::Deserializer<'de>,
    T: serde::Deserialize<'de>,
{
    T::deserialize(deserializer).map(Some)
}

fn is_default_step_series(series: &Option<u8>) -> bool {
    series.is_none_or(|series| series == 1)
}

#[derive(Clone, Debug, Default, Eq, PartialEq, serde::Deserialize, serde::Serialize)]
#[serde(deny_unknown_fields)]
pub struct TextAppearance {
    #[serde(skip_serializing_if = "Option::is_none")]
    background: Option<String>,
    #[serde(skip_serializing_if = "Option::is_none")]
    outline: Option<TextOutline>,
}

#[derive(Clone, Debug, Eq, PartialEq, serde::Deserialize, serde::Serialize)]
#[serde(deny_unknown_fields)]
struct TextOutline {
    color: String,
    width: u8,
}

impl TextAppearance {
    pub fn is_empty(&self) -> bool {
        self.background.is_none() && self.outline.is_none()
    }

    pub fn valid(&self) -> bool {
        self.background.as_deref().is_none_or(valid_hex_color)
            && self.outline.as_ref().is_none_or(|outline| {
                valid_hex_color(&outline.color) && (1..=12).contains(&outline.width)
            })
    }

    fn color_capacity(&self) -> usize {
        self.background.as_ref().map_or(0, String::capacity)
            + self
                .outline
                .as_ref()
                .map_or(0, |value| value.color.capacity())
    }
}

#[derive(Clone, Copy, Debug, Default, Eq, PartialEq, serde::Deserialize, serde::Serialize)]
#[serde(rename_all = "camelCase")]
pub enum FontStyle {
    #[default]
    Normal,
    Bold,
    Italic,
    BoldItalic,
}

#[derive(Clone, Copy, Debug, Default, Eq, PartialEq, serde::Deserialize, serde::Serialize)]
#[serde(rename_all = "lowercase")]
pub enum LineStyle {
    #[default]
    Solid,
    Dashed,
    Dotted,
}

impl LineStyle {
    pub fn is_solid(&self) -> bool {
        *self == Self::Solid
    }
}

#[derive(Clone, Copy, Debug, Default, Eq, PartialEq, serde::Deserialize, serde::Serialize)]
#[serde(rename_all = "lowercase")]
pub enum StepStyle {
    #[default]
    Arabic,
    Roman,
    Circled,
    Uppercase,
    Lowercase,
}

#[derive(Clone, Debug, serde::Deserialize, serde::Serialize)]
#[serde(rename_all = "lowercase")]
enum MaskShape {
    Rectangle,
    Ellipse,
}

#[derive(Clone, Debug, PartialEq, serde::Deserialize, serde::Serialize)]
#[serde(deny_unknown_fields)]
struct AnnotationPoint {
    x: f64,
    y: f64,
}

const MAX_ANNOTATIONS: usize = 100;
const MAX_STROKE_POINTS: usize = 256;

impl AnnotationDocument {
    pub fn is_empty(&self) -> bool {
        self.operations.is_empty()
    }

    pub fn memory_bytes(&self) -> u64 {
        (self.operations.capacity() * std::mem::size_of::<Annotation>()) as u64
            + self
                .operations
                .iter()
                .map(|op| {
                    (op.tool.capacity()
                        + op.color.capacity()
                        + op.font_family.capacity()
                        + op.text.capacity()
                        + op.text_appearance.color_capacity()
                        + op.points.as_ref().map_or(0, |points| {
                            points.capacity() * std::mem::size_of::<AnnotationPoint>()
                        })) as u64
                })
                .sum::<u64>()
    }

    pub fn validate(&self, width: u32, height: u32) -> Result<(), String> {
        let bounded =
            |number: f64, min: f64, max: f64| number.is_finite() && number >= min && number <= max;
        let valid_point = |point: &AnnotationPoint| {
            bounded(point.x, 0.0, f64::from(width)) && bounded(point.y, 0.0, f64::from(height))
        };
        if self.operations.len() > MAX_ANNOTATIONS || self.memory_bytes() > 512 * 1024 {
            return Err("标注文档超出限制。".into());
        }
        for operation in &self.operations {
            let tool = operation.tool.as_str();
            let valid_step = if tool == "step" {
                matches!(operation.step_number, Some(1..=3999))
                    && operation.step_style.is_some()
                    && operation
                        .step_series
                        .is_none_or(|series| (1..=MAX_ANNOTATIONS).contains(&usize::from(series)))
            } else {
                operation.step_number.is_none()
                    && operation.step_series.is_none()
                    && operation.step_style.is_none()
            };
            let valid_rotation = operation.rotation.is_none_or(|degrees| {
                matches!(tool, "text" | "rectangle" | "roundedRectangle" | "ellipse")
                    && (-180..=180).contains(&degrees)
            });
            let valid_magnification = if tool == "magnify" {
                operation
                    .magnification
                    .is_none_or(|factor| (2..=4).contains(&factor))
                    && operation.mask_shape.is_none()
                    && operation.start.x != operation.end.x
                    && operation.start.y != operation.end.y
            } else {
                operation.magnification.is_none()
            };
            let valid_path = match tool {
                "highlighter" | "eraser" if operation.mask_shape.is_some() => {
                    operation.points.is_none()
                        && operation.start.x != operation.end.x
                        && operation.start.y != operation.end.y
                }
                "pencil" | "highlighter" | "polyline" | "eraser" => {
                    let min = if tool == "polyline" { 2 } else { 1 };
                    operation.points.as_ref().is_some_and(|points| {
                        (min..=MAX_STROKE_POINTS).contains(&points.len())
                            && points.first() == Some(&operation.start)
                            && points.last() == Some(&operation.end)
                            && points.iter().all(valid_point)
                    })
                }
                _ => operation.points.is_none(),
            };
            if !matches!(
                tool,
                "text"
                    | "step"
                    | "line"
                    | "arrow"
                    | "reverseArrow"
                    | "doubleArrow"
                    | "rectangle"
                    | "roundedRectangle"
                    | "ellipse"
                    | "mosaic"
                    | "blur"
                    | "pencil"
                    | "highlighter"
                    | "magnify"
                    | "polyline"
                    | "eraser"
            ) || !valid_point(&operation.start)
                || !valid_point(&operation.end)
                || !bounded(operation.line_width, 1.0, 64.0)
                || !bounded(operation.font_size, 8.0, 256.0)
                || !bounded(operation.block_size, 2.0, 128.0)
                || operation.font_family.chars().count() > 80
                || operation.text.chars().count() > 2000
                || !operation.text_appearance.valid()
                || (tool != "text" && !operation.text_appearance.is_empty())
                || !valid_step
                || !valid_magnification
                || !valid_rotation
                || !valid_path
                || (!operation.line_style.is_solid()
                    && !matches!(
                        tool,
                        "line"
                            | "arrow"
                            | "reverseArrow"
                            | "doubleArrow"
                            | "rectangle"
                            | "roundedRectangle"
                            | "ellipse"
                            | "pencil"
                            | "polyline"
                    ))
                || !valid_hex_color(&operation.color)
            {
                return Err("标注文档参数无效。".into());
            }
        }
        Ok(())
    }
}

#[cfg(test)]
mod document_tests {
    use super::*;
    fn document() -> AnnotationDocument {
        serde_json::from_str(r##"{"operations":[{"tool":"text","start":{"x":2,"y":3},"end":{"x":2,"y":3},"color":"#ed3434","lineWidth":3,"fontFamily":"Arial","fontSize":24,"text":"原位文字","blockSize":12}]}"##).unwrap()
    }

    #[test]
    fn text_appearance_is_optional_and_limited_to_valid_text_operations() {
        let mut document = serde_json::to_value(document()).unwrap();
        assert!(document["operations"][0].get("textAppearance").is_none());
        document["operations"][0]["textAppearance"] = serde_json::json!({
            "background": "#ffffff",
            "outline": { "color": "#222222", "width": 3 },
        });
        let parsed: AnnotationDocument = serde_json::from_value(document.clone()).unwrap();
        assert!(parsed.validate(200, 100).is_ok());
        assert_eq!(serde_json::to_value(parsed).unwrap(), document);

        for (field, invalid) in [
            ("tool", serde_json::json!("rectangle")),
            (
                "textAppearance",
                serde_json::json!({ "background": "url(https://example.com)" }),
            ),
            (
                "textAppearance",
                serde_json::json!({ "outline": { "color": "#222222", "width": 13 } }),
            ),
        ] {
            let mut rejected = document.clone();
            rejected["operations"][0][field] = invalid;
            let parsed: AnnotationDocument = serde_json::from_value(rejected).unwrap();
            assert!(parsed.validate(200, 100).is_err());
        }
    }

    #[test]
    fn validates_bounded_source_paths_and_preserves_legacy_documents() {
        let legacy = serde_json::to_value(document()).unwrap();
        assert!(legacy["operations"][0].get("points").is_none());
        let mut json = legacy.clone();
        let operation = &mut json["operations"][0];
        operation["tool"] = "pencil".into();
        operation["points"] = serde_json::json!([
            { "x": 2.0, "y": 3.0 },
            { "x": 20.0, "y": 10.0 },
            { "x": 2.0, "y": 3.0 }
        ]);
        let mut valid: AnnotationDocument = serde_json::from_value(json.clone()).unwrap();
        let with_points = valid.memory_bytes();
        let points = valid.operations[0].points.take().unwrap();
        assert_eq!(
            with_points - valid.memory_bytes(),
            (points.capacity() * std::mem::size_of::<AnnotationPoint>()) as u64
        );
        valid.operations[0].points = Some(points);
        valid.validate(200, 100).unwrap();
        assert_eq!(serde_json::to_value(valid).unwrap(), json);

        for tool in ["pencil", "highlighter", "eraser", "polyline", "text"] {
            json["operations"][0]["tool"] = tool.into();
            let valid: AnnotationDocument = serde_json::from_value(json.clone()).unwrap();
            assert_eq!(valid.validate(200, 100).is_ok(), tool != "text");
        }
        json["operations"][0]["tool"] = "polyline".into();
        let mut invalid: AnnotationDocument = serde_json::from_value(json).unwrap();
        let points = invalid.operations[0].points.as_mut().unwrap();
        points[1].x = 201.0;
        assert!(invalid.validate(200, 100).is_err());
        let points = invalid.operations[0].points.as_mut().unwrap();
        points[1].x = 20.0;
        points[2].x = 3.0;
        assert!(invalid.validate(200, 100).is_err());
        let points = invalid.operations[0].points.as_mut().unwrap();
        points.truncate(1);
        assert!(invalid.validate(200, 100).is_err());
        let points = invalid.operations[0].points.as_mut().unwrap();
        points.resize(MAX_STROKE_POINTS + 1, AnnotationPoint { x: 2.0, y: 3.0 });
        assert!(invalid.validate(200, 100).is_err());
    }

    #[test]
    fn validates_patterned_strokes_only_for_supported_annotations() {
        let mut json = serde_json::to_value(document()).unwrap();
        json["operations"][0]["tool"] = "line".into();
        let legacy: AnnotationDocument = serde_json::from_value(json.clone()).unwrap();
        legacy.validate(200, 100).unwrap();
        assert_eq!(legacy.operations[0].line_style, LineStyle::Solid);
        assert_eq!(serde_json::to_value(legacy).unwrap(), json);

        for style in ["dashed", "dotted"] {
            for (tool, supported) in [
                ("line", true),
                ("arrow", true),
                ("reverseArrow", true),
                ("doubleArrow", true),
                ("rectangle", true),
                ("roundedRectangle", true),
                ("ellipse", true),
                ("pencil", true),
                ("polyline", true),
                ("text", false),
                ("step", false),
                ("mosaic", false),
                ("blur", false),
                ("highlighter", false),
                ("eraser", false),
            ] {
                let mut fixture = json.clone();
                let operation = &mut fixture["operations"][0];
                operation["tool"] = tool.into();
                operation["lineStyle"] = style.into();
                if matches!(tool, "pencil" | "polyline" | "highlighter" | "eraser") {
                    operation["end"] = serde_json::json!({ "x": 20.0, "y": 10.0 });
                    operation["points"] = serde_json::json!([operation["start"], operation["end"]]);
                }
                if tool == "step" {
                    operation["stepNumber"] = 1.into();
                    operation["stepStyle"] = "arabic".into();
                }
                let document: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
                assert_eq!(
                    document.validate(200, 100).is_ok(),
                    supported,
                    "{tool} {style}"
                );
                assert_eq!(serde_json::to_value(document).unwrap(), fixture);
            }
        }
        json["operations"][0]["lineStyle"] = "unknown".into();
        assert!(serde_json::from_value::<AnnotationDocument>(json).is_err());
    }

    #[test]
    fn highlighter_and_eraser_choose_exactly_one_bounded_stroke_geometry() {
        let mut legacy = serde_json::to_value(document()).unwrap();
        legacy["operations"][0]["end"] = serde_json::json!({ "x": 20.0, "y": 16.0 });
        let start = legacy["operations"][0]["start"].clone();
        let end = legacy["operations"][0]["end"].clone();
        let points = serde_json::json!([start, end]);
        for tool in ["highlighter", "eraser"] {
            legacy["operations"][0]["tool"] = tool.into();
            let without_geometry: AnnotationDocument =
                serde_json::from_value(legacy.clone()).unwrap();
            assert!(without_geometry.validate(200, 100).is_err());

            let mut freehand = legacy.clone();
            freehand["operations"][0]["points"] = points.clone();
            let old: AnnotationDocument = serde_json::from_value(freehand.clone()).unwrap();
            old.validate(200, 100).unwrap();
            assert_eq!(serde_json::to_value(old).unwrap(), freehand);

            for shape in ["rectangle", "ellipse"] {
                let mut shaped = legacy.clone();
                shaped["operations"][0]["maskShape"] = shape.into();
                let parsed: AnnotationDocument = serde_json::from_value(shaped.clone()).unwrap();
                parsed.validate(200, 100).unwrap();
                assert_eq!(serde_json::to_value(parsed).unwrap(), shaped);

                let mut mixed = shaped.clone();
                mixed["operations"][0]["points"] = points.clone();
                let mixed: AnnotationDocument = serde_json::from_value(mixed).unwrap();
                assert!(mixed.validate(200, 100).is_err());

                for axis in ["x", "y"] {
                    let mut empty = shaped.clone();
                    let operation = &mut empty["operations"][0];
                    operation["end"][axis] = operation["start"][axis].clone();
                    let empty: AnnotationDocument = serde_json::from_value(empty).unwrap();
                    assert!(empty.validate(200, 100).is_err());
                }
                shaped["operations"][0]["end"]["x"] = 201.into();
                let outside: AnnotationDocument = serde_json::from_value(shaped).unwrap();
                assert!(outside.validate(200, 100).is_err());
            }
        }
    }

    #[test]
    fn redaction_shape_is_bounded_and_legacy_documents_remain_rectangular() {
        let old = document();
        assert!(old.operations[0].mask_shape.is_none());
        let mut json = serde_json::to_value(old).unwrap();
        assert!(json["operations"][0].get("maskShape").is_none());
        json["operations"][0]["maskShape"] = "ellipse".into();
        for tool in ["mosaic", "blur", "text"] {
            json["operations"][0]["tool"] = tool.into();
            let parsed: AnnotationDocument = serde_json::from_value(json.clone()).unwrap();
            parsed.validate(200, 100).unwrap();
            assert_eq!(serde_json::to_value(parsed).unwrap(), json);
        }
        json["operations"][0]["maskShape"] = "triangle".into();
        assert!(serde_json::from_value::<AnnotationDocument>(json).is_err());
    }

    #[test]
    fn magnify_round_trips_without_a_factor_and_accepts_supported_integers() {
        let mut fixture = serde_json::to_value(document()).unwrap();
        let operation = &mut fixture["operations"][0];
        operation["tool"] = "magnify".into();
        operation["start"] = serde_json::json!({"x": 20.0, "y": 16.0});
        operation["text"] = "".into();

        let omitted: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
        omitted.validate(200, 100).unwrap();
        assert!(omitted.operations[0].magnification.is_none());
        assert_eq!(serde_json::to_value(omitted).unwrap(), fixture);

        for factor in [2, 3, 4] {
            fixture["operations"][0]["magnification"] = factor.into();
            let parsed: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
            parsed.validate(200, 100).unwrap();
            assert_eq!(serde_json::to_value(parsed).unwrap(), fixture);
        }

        for factor in [0, 1, 5, 255] {
            fixture["operations"][0]["magnification"] = factor.into();
            let parsed: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
            assert!(parsed.validate(200, 100).is_err());
        }
        for factor in [
            serde_json::json!(-1),
            serde_json::json!(256),
            serde_json::json!(2.5),
            serde_json::json!("2"),
            serde_json::Value::Null,
        ] {
            fixture["operations"][0]["magnification"] = factor;
            assert!(serde_json::from_value::<AnnotationDocument>(fixture.clone()).is_err());
        }
    }

    #[test]
    fn magnify_requires_a_nonempty_rectangle_and_factors_belong_only_to_magnify() {
        let mut magnify = document();
        let operation = &mut magnify.operations[0];
        operation.tool = "magnify".into();
        operation.start = AnnotationPoint { x: 20.0, y: 16.0 };
        operation.magnification = Some(2);
        magnify.validate(200, 100).unwrap();

        let mut invalid = magnify.clone();
        invalid.operations[0].end.x = invalid.operations[0].start.x;
        assert!(invalid.validate(200, 100).is_err());
        invalid = magnify.clone();
        invalid.operations[0].end.y = invalid.operations[0].start.y;
        assert!(invalid.validate(200, 100).is_err());
        invalid = magnify.clone();
        invalid.operations[0].start.x = 201.0;
        assert!(invalid.validate(200, 100).is_err());
        invalid = magnify.clone();
        invalid.operations[0].mask_shape = Some(MaskShape::Rectangle);
        assert!(invalid.validate(200, 100).is_err());
        invalid = magnify.clone();
        invalid.operations[0].points = Some(vec![invalid.operations[0].start.clone()]);
        assert!(invalid.validate(200, 100).is_err());
        invalid = magnify.clone();
        invalid.operations[0].line_style = LineStyle::Dotted;
        assert!(invalid.validate(200, 100).is_err());

        for tool in ["line", "text", "blur"] {
            let mut other = magnify.clone();
            other.operations[0].tool = tool.into();
            assert!(other.validate(200, 100).is_err());
            other.operations[0].magnification = None;
            assert!(other.validate(200, 100).is_ok());
        }
    }

    #[test]
    fn text_rotation_preserves_legacy_omission_and_exact_text_style() {
        let mut fixture = serde_json::to_value(document()).unwrap();
        let operation = &mut fixture["operations"][0];
        operation["start"] = serde_json::json!({"x": 23.25, "y": 16.5});
        operation["end"] = serde_json::json!({"x": 87.5, "y": 44.75});
        operation["fontStyle"] = "boldItalic".into();
        operation["textAppearance"] = serde_json::json!({
            "background": "#fff3ac",
            "outline": {"color": "#255a8c", "width": 4},
        });

        let legacy: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
        legacy.validate(200, 100).unwrap();
        assert!(legacy.operations[0].rotation.is_none());
        assert_eq!(serde_json::to_value(legacy).unwrap(), fixture);

        for degrees in [-180, -90, -1, 0, 1, 90, 180] {
            fixture["operations"][0]["rotation"] = degrees.into();
            let rotated: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
            rotated.validate(200, 100).unwrap();
            assert_eq!(rotated.operations[0].rotation, Some(degrees));
            assert_eq!(serde_json::to_value(rotated).unwrap(), fixture);
        }
    }

    #[test]
    fn shape_rotation_preserves_legacy_geometry_and_line_patterns() {
        for tool in ["rectangle", "roundedRectangle", "ellipse"] {
            let mut fixture = serde_json::to_value(document()).unwrap();
            fixture["operations"][0]["tool"] = tool.into();
            let legacy: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
            legacy.validate(200, 100).unwrap();
            assert_eq!(legacy.operations[0].start, legacy.operations[0].end);
            assert!(legacy.operations[0].rotation.is_none());
            assert_eq!(serde_json::to_value(legacy).unwrap(), fixture);

            fixture["operations"][0]["end"] = serde_json::json!({"x": 80.5, "y": 39.25});
            for pattern in [None, Some("dashed"), Some("dotted")] {
                let mut styled = fixture.clone();
                if let Some(pattern) = pattern {
                    styled["operations"][0]["lineStyle"] = pattern.into();
                }
                for degrees in [-180, -45, 0, 45, 180] {
                    styled["operations"][0]["rotation"] = degrees.into();
                    let rotated: AnnotationDocument =
                        serde_json::from_value(styled.clone()).unwrap();
                    rotated.validate(200, 100).unwrap();
                    assert_eq!(rotated.operations[0].rotation, Some(degrees));
                    assert_eq!(serde_json::to_value(rotated).unwrap(), styled);
                }
            }
        }
    }

    #[test]
    fn rotation_rejects_invalid_values_and_angles_on_unsupported_tools() {
        let mut fixture = serde_json::to_value(document()).unwrap();
        for degrees in [-32768, -181, 181, 32767] {
            fixture["operations"][0]["rotation"] = degrees.into();
            let invalid: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
            assert!(invalid.validate(200, 100).is_err());
        }
        for degrees in [
            serde_json::json!(-32769),
            serde_json::json!(32768),
            serde_json::json!(22.5),
            serde_json::json!(1e100),
            serde_json::json!("45"),
            serde_json::json!(true),
            serde_json::Value::Null,
        ] {
            fixture["operations"][0]["rotation"] = degrees;
            assert!(serde_json::from_value::<AnnotationDocument>(fixture.clone()).is_err());
        }

        let mut valid = document();
        valid.operations[0].end = AnnotationPoint { x: 50.0, y: 30.0 };
        for tool in ["line", "arrow", "mosaic", "magnify"] {
            valid.operations[0].tool = tool.into();
            valid.operations[0].rotation = None;
            valid.validate(200, 100).unwrap();
            for degrees in [-180, 0, 180] {
                valid.operations[0].rotation = Some(degrees);
                assert!(valid.validate(200, 100).is_err());
            }
        }
    }

    #[test]
    fn validates_step_numbers_presets_and_font_style() {
        let mut json = serde_json::to_value(document()).unwrap();
        let operation = &mut json["operations"][0];
        operation["tool"] = "step".into();
        operation["stepNumber"] = 12.into();
        operation["fontStyle"] = "boldItalic".into();
        for style in ["uppercase", "lowercase", "circled"] {
            json["operations"][0]["stepStyle"] = style.into();
            let valid: AnnotationDocument = serde_json::from_value(json.clone()).unwrap();
            assert!(valid.validate(200, 100).is_ok());
            assert_eq!(serde_json::to_value(valid).unwrap(), json);
        }
        for number in [0, 4000] {
            json["operations"][0]["stepNumber"] = number.into();
            let invalid: AnnotationDocument = serde_json::from_value(json.clone()).unwrap();
            assert!(invalid.validate(200, 100).is_err());
        }
        json["operations"][0]["stepStyle"] = "other".into();
        assert!(serde_json::from_value::<AnnotationDocument>(json).is_err());
    }

    #[test]
    fn step_series_omits_the_legacy_default_and_roundtrips_independent_numbers() {
        let mut fixture = document();
        let step = &mut fixture.operations[0];
        step.tool = "step".into();
        step.step_number = Some(1);
        step.step_style = Some(StepStyle::Circled);
        let legacy = serde_json::to_value(&fixture).unwrap();
        let parsed: AnnotationDocument = serde_json::from_value(legacy.clone()).unwrap();
        parsed.validate(200, 100).unwrap();
        assert!(parsed.operations[0].step_series.is_none());
        assert!(legacy["operations"][0].get("stepSeries").is_none());
        assert_eq!(serde_json::to_value(parsed).unwrap(), legacy);

        let mut explicit_default = legacy.clone();
        explicit_default["operations"][0]["stepSeries"] = 1.into();
        let parsed: AnnotationDocument = serde_json::from_value(explicit_default.clone()).unwrap();
        parsed.validate(200, 100).unwrap();
        assert_eq!(parsed.operations[0].step_series, Some(1));
        assert_eq!(serde_json::to_value(parsed).unwrap(), legacy);

        let mut other_series = legacy["operations"][0].clone();
        other_series["stepSeries"] = 2.into();
        let mut last_series = other_series.clone();
        last_series["stepSeries"] = MAX_ANNOTATIONS.into();
        explicit_default["operations"]
            .as_array_mut()
            .unwrap()
            .extend([other_series.clone(), last_series.clone()]);
        let parsed: AnnotationDocument = serde_json::from_value(explicit_default).unwrap();
        parsed.validate(200, 100).unwrap();
        assert_eq!(
            serde_json::to_value(parsed).unwrap()["operations"],
            serde_json::json!([legacy["operations"][0], other_series, last_series]),
        );
    }

    #[test]
    fn step_series_rejects_invalid_values_and_non_step_operations() {
        let mut fixture = serde_json::to_value(document()).unwrap();
        for series in [1, 2] {
            fixture["operations"][0]["stepSeries"] = series.into();
            let invalid: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
            assert!(invalid.validate(200, 100).is_err());
        }

        let step = &mut fixture["operations"][0];
        step["tool"] = "step".into();
        step["stepNumber"] = 1.into();
        step["stepStyle"] = "circled".into();
        for series in [0, MAX_ANNOTATIONS + 1, 255] {
            fixture["operations"][0]["stepSeries"] = series.into();
            let invalid: AnnotationDocument = serde_json::from_value(fixture.clone()).unwrap();
            assert!(invalid.validate(200, 100).is_err());
        }
        for series in [
            serde_json::json!(-1),
            serde_json::json!(256),
            serde_json::json!(1.5),
            serde_json::json!("1"),
            serde_json::json!(true),
            serde_json::Value::Null,
        ] {
            fixture["operations"][0]["stepSeries"] = series;
            assert!(serde_json::from_value::<AnnotationDocument>(fixture.clone()).is_err());
        }
    }

    #[test]
    fn document_roundtrip_keeps_objects_and_rejects_untrusted_parameters() {
        let valid = document();
        valid.validate(200, 100).unwrap();
        let roundtrip: AnnotationDocument =
            serde_json::from_slice(&serde_json::to_vec(&valid).unwrap()).unwrap();
        assert_eq!(roundtrip.operations[0].text, "原位文字");
        let mut invalid = document();
        invalid.operations[0].start.x = f64::NAN;
        assert!(invalid.validate(200, 100).is_err());
        invalid = document();
        invalid.operations[0].end.y = 101.0;
        assert!(invalid.validate(200, 100).is_err());
        invalid = document();
        invalid.operations[0].tool = "unknown".into();
        assert!(invalid.validate(200, 100).is_err());
        invalid = document();
        invalid.operations = vec![invalid.operations[0].clone(); 101];
        assert!(invalid.validate(200, 100).is_err());
        invalid = document();
        invalid.operations[0].text = "x".repeat(2001);
        assert!(invalid.validate(200, 100).is_err());
    }
}
