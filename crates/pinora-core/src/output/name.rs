use std::{fmt::Write, ops::Range};

pub const DEFAULT_NAME_TEMPLATE: &str = "Pinora_$yyyyMMddhhmmss$";

const MAX_STEM_BYTES: usize = 240;
const DATE_FIELDS: [(&str, Range<usize>); 8] = [
    ("yyyy", 0..4),
    ("yy", 2..4),
    ("MM", 4..6),
    ("dd", 6..8),
    ("HH", 8..10),
    ("hh", 8..10),
    ("mm", 10..12),
    ("ss", 12..14),
];

#[derive(Debug)]
enum Part<'a> {
    Literal(&'a str),
    Date(Range<usize>),
    Sequence,
}

/// A filename stem with date fields and an optional explicit collision counter.
#[derive(Debug)]
pub struct OutputNameTemplate<'a> {
    parts: Vec<Part<'a>>,
    includes_sequence: bool,
}

impl<'a> OutputNameTemplate<'a> {
    pub fn parse(template: &'a str) -> Result<Self, &'static str> {
        // Escaping a dollar or surrounding a two-digit date field has the
        // largest source-to-rendered length ratio, at two to one.
        if template.len() > MAX_STEM_BYTES * 2 {
            return Err("文件名模板太长。");
        }
        let mut parts = Vec::new();
        let mut includes_sequence = false;
        let mut tail = template;
        while let Some((literal, after_dollar)) = tail.split_once('$') {
            push_literal(&mut parts, literal);
            if let Some(rest) = after_dollar.strip_prefix('$') {
                parts.push(Part::Literal("$"));
                tail = rest;
                continue;
            }
            let (group, rest) = after_dollar
                .split_once('$')
                .ok_or("文件名模板中的 $ 未闭合。")?;
            if group == "seq" {
                parts.push(Part::Sequence);
                includes_sequence = true;
            } else {
                push_date_group(&mut parts, group)?;
            }
            tail = rest;
        }
        push_literal(&mut parts, tail);
        let template = Self {
            parts,
            includes_sequence,
        };
        // Validate through the longest sequence used by quick save.
        template.render_stem("20000102130405", 1000)?;
        Ok(template)
    }

    pub fn includes_sequence(&self) -> bool {
        self.includes_sequence
    }

    pub fn render_stem(&self, timestamp: &str, sequence: usize) -> Result<String, &'static str> {
        if timestamp.len() != 14 || !timestamp.bytes().all(|byte| byte.is_ascii_digit()) {
            return Err("Invalid save timestamp");
        }
        let mut stem = String::new();
        for part in &self.parts {
            match part {
                Part::Literal(literal) => stem.push_str(literal),
                Part::Date(range) => stem.push_str(&timestamp[range.clone()]),
                Part::Sequence => {
                    write!(stem, "{sequence:03}").expect("writing to String succeeds")
                }
            }
        }
        check_stem(&stem)?;
        Ok(stem)
    }
}

fn push_literal<'a>(parts: &mut Vec<Part<'a>>, literal: &'a str) {
    if !literal.is_empty() {
        parts.push(Part::Literal(literal));
    }
}

fn push_date_group<'a>(parts: &mut Vec<Part<'a>>, mut group: &'a str) -> Result<(), &'static str> {
    let mut has_field = false;
    while !group.is_empty() {
        if let Some((rest, range)) = DATE_FIELDS
            .into_iter()
            .find_map(|(field, range)| group.strip_prefix(field).map(|rest| (rest, range)))
        {
            parts.push(Part::Date(range));
            has_field = true;
            group = rest;
        } else {
            let end = group
                .find(|character: char| character.is_ascii_alphanumeric())
                .unwrap_or(group.len());
            if end == 0 {
                return Err("文件名模板包含未知的日期标记。");
            }
            let (literal, rest) = group.split_at(end);
            parts.push(Part::Literal(literal));
            group = rest;
        }
    }
    if !has_field {
        return Err("文件名模板包含未知的日期标记。");
    }
    Ok(())
}

fn check_stem(stem: &str) -> Result<(), &'static str> {
    if stem.is_empty() || stem.len() > MAX_STEM_BYTES {
        return Err("文件名长度必须为 1 到 240 字节。");
    }
    if stem.ends_with([' ', '.'])
        || stem.contains(['<', '>', ':', '"', '/', '\\', '|', '?', '*'])
        || stem.chars().any(char::is_control)
    {
        return Err("文件名包含不支持的字符。");
    }
    let first = stem
        .split('.')
        .next()
        .unwrap_or_default()
        .trim_end_matches(' ')
        .to_ascii_uppercase();
    if matches!(
        first.as_str(),
        "CON" | "PRN" | "AUX" | "NUL" | "CLOCK$" | "CONIN$" | "CONOUT$"
    ) || first
        .strip_prefix("COM")
        .or_else(|| first.strip_prefix("LPT"))
        .is_some_and(|number| {
            matches!(number.as_bytes(), [b'1'..=b'9']) || matches!(number, "¹" | "²" | "³")
        })
    {
        return Err("文件名使用了系统保留名称。");
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    const TIMESTAMP: &str = "20261113090405";

    #[test]
    fn renders_default_and_both_hour_symbols_from_local_digits() {
        let default = OutputNameTemplate::parse(DEFAULT_NAME_TEMPLATE).unwrap();
        assert_eq!(
            default.render_stem(TIMESTAMP, 1).unwrap(),
            "Pinora_20261113090405"
        );
        assert!(!default.includes_sequence());
        let template = OutputNameTemplate::parse("$yyyy-MM-dd$_$yy$.$HH-mm-ss$.$hh$").unwrap();
        assert_eq!(
            template.render_stem("20260102170405", 1).unwrap(),
            "2026-01-02_26.17-04-05.17"
        );
    }

    #[test]
    fn renders_unicode_dots_literal_dollars_and_sequence() {
        let template = OutputNameTemplate::parse("留存.$$.$yyyy年MM月dd日$$seq$_%title%").unwrap();
        assert!(template.includes_sequence());
        assert_eq!(
            template.render_stem(TIMESTAMP, 1).unwrap(),
            "留存.$.2026年11月13日001_%title%"
        );
        assert_eq!(
            template.render_stem(TIMESTAMP, 42).unwrap(),
            "留存.$.2026年11月13日042_%title%"
        );
        assert_eq!(
            template.render_stem(TIMESTAMP, 1000).unwrap(),
            "留存.$.2026年11月13日1000_%title%"
        );
        assert!(!OutputNameTemplate::parse("$$seq$$")
            .unwrap()
            .includes_sequence());
    }

    #[test]
    fn rejects_invalid_syntax_and_unsafe_portable_names() {
        for invalid in [
            "",
            ".",
            "..",
            " $yyyy$.",
            "尾部 ",
            "../escape",
            "x\\y",
            "x:y",
            "x?y",
            "x*y",
            "x|y",
            "x\"y",
            "x<y",
            "x>y",
            "x\ny",
            "x\u{85}y",
            "Con",
            "cOn .etc.png",
            "PRN.a",
            "nul",
            "AUX.a",
            "COM1",
            "lpt9.foo",
            "LPT³.png",
            "conout$$.a",
            "$yyyy",
            "zzz$",
            "$unknown$",
            "$yyyy-fake$",
            "$yyyy-02$",
            "$---$",
            "$seq:4$",
        ] {
            assert!(
                OutputNameTemplate::parse(invalid).is_err(),
                "accepted {invalid:?}"
            );
        }
        for valid in [
            "COM0",
            "COM10.txt",
            "AUXILIARY",
            "name.with.dots",
            ".hidden",
            "100%",
        ] {
            assert!(
                OutputNameTemplate::parse(valid).is_ok(),
                "rejected {valid:?}"
            );
        }
    }

    #[test]
    fn enforces_utf8_byte_limit_and_revalidates_rendering() {
        let at_limit = "图".repeat(80);
        assert!(OutputNameTemplate::parse(&at_limit).is_ok());
        assert!(OutputNameTemplate::parse(&format!("{at_limit}_")).is_err());
        let escaped_at_limit = "$$".repeat(240);
        assert_eq!(
            OutputNameTemplate::parse(&escaped_at_limit)
                .unwrap()
                .render_stem(TIMESTAMP, 1)
                .unwrap(),
            "$".repeat(240)
        );
        let dated_sequence = format!("{}$seq$", "a".repeat(236));
        let template = OutputNameTemplate::parse(&dated_sequence).unwrap();
        assert!(template.render_stem(TIMESTAMP, usize::MAX).is_err());
        assert!(template.render_stem("2026-11-13", 1).is_err());
        assert!(template.render_stem("2026111309040x", 1).is_err());
    }
}
