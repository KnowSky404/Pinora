use rxing::{helpers::detect_multiple_in_luma_with_hints, BarcodeFormat, DecodeHints, Exceptions};

use crate::{capture::CapturedImage, ocr, output::decode_captured_pixels};

pub fn working_bytes(image: &CapturedImage) -> Result<u64, String> {
    ocr::validate_dimensions(image.width, image.height)?;
    // Reserve the decoded RGBA image, luminance plane, scanner intermediates, and PNG scratch.
    Ok(u64::from(image.width) * u64::from(image.height) * 16 + 8 * 1024 * 1024)
}

pub fn scan(image: &CapturedImage) -> Result<String, String> {
    ocr::validate_dimensions(image.width, image.height)?;
    let rgba = decode_captured_pixels(&image.png, image.width, image.height)?;
    let mut luma = Vec::new();
    luma.try_reserve_exact(rgba.len() / 4)
        .map_err(|_| "无法分配扫码图片。")?;
    luma.extend(rgba.chunks_exact(4).map(|pixel| {
        let gray =
            (77 * u32::from(pixel[0]) + 150 * u32::from(pixel[1]) + 29 * u32::from(pixel[2])) / 256;
        let alpha = u32::from(pixel[3]);
        ((gray * alpha + 255 * (255 - alpha) + 127) / 255) as u8
    }));
    drop(rgba);

    let mut hints = DecodeHints {
        PossibleFormats: Some(
            [
                BarcodeFormat::QR_CODE,
                BarcodeFormat::CODE_128,
                BarcodeFormat::CODE_39,
                BarcodeFormat::CODE_93,
                BarcodeFormat::EAN_8,
                BarcodeFormat::EAN_13,
                BarcodeFormat::UPC_A,
                BarcodeFormat::UPC_E,
                BarcodeFormat::ITF,
                BarcodeFormat::CODABAR,
            ]
            .into_iter()
            .collect(),
        ),
        AlsoInverted: Some(true),
        ..DecodeHints::default()
    };
    let codes =
        match detect_multiple_in_luma_with_hints(luma, image.width, image.height, &mut hints) {
            Ok(codes) => codes,
            Err(Exceptions::NotFoundException(_)) => return Ok(String::new()),
            Err(_) => return Err("扫码失败，请检查图片后重试。".into()),
        };
    let mut text = String::new();
    for code in &codes {
        let decoded = code.getText();
        if decoded.is_empty() {
            continue;
        }
        if text.len() + decoded.len() + 2 > ocr::MAX_OCR_TEXT_BYTES {
            return Err("扫码结果超过文字长度上限，请分块截图。".into());
        }
        if !text.is_empty() {
            text.push_str("\n\n");
        }
        text.push_str(decoded);
    }
    Ok(text)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{capture::CaptureSource, output::encode_preview};

    // Fixed symbols for "Pinora offline" and the EAN-13 number below.
    const QR: [&str; 21] = [
        "111111101100101111111",
        "100000100100101000001",
        "101110101010101011101",
        "101110101001001011101",
        "101110101111001011101",
        "100000100000001000001",
        "111111101010101111111",
        "000000000110000000000",
        "111100101011010011101",
        "100011011110011110001",
        "011001100100010100011",
        "110110011010100011010",
        "010110101001001100000",
        "000000001011111010111",
        "111111100101011010100",
        "100000100101110001101",
        "101110100011100001110",
        "101110101110100001110",
        "101110101001101001000",
        "100000101011011010001",
        "111111101101111011100",
    ];
    const EAN: &str = "10100010110100111011001100100110111101001110101010110011011011001000010101110010011101000100101";

    fn fixture(rows: &[&str], transparent_quiet_zone: bool) -> CapturedImage {
        const SCALE: usize = 4;
        const QUIET: usize = 12;
        let width = (rows[0].len() + QUIET * 2) * SCALE;
        let height = (rows.len() + QUIET * 2) * SCALE;
        let mut rgba = vec![0; width * height * 4];
        for (index, pixel) in rgba.chunks_exact_mut(4).enumerate() {
            let x = (index % width / SCALE).checked_sub(QUIET);
            let y = (index / width / SCALE).checked_sub(QUIET);
            match y
                .and_then(|y| rows.get(y))
                .and_then(|row| row.as_bytes().get(x?))
            {
                Some(b'1') => pixel[3] = 255,
                Some(_) => pixel.fill(255),
                None if !transparent_quiet_zone => pixel.fill(255),
                None => {}
            }
        }
        encode_preview(CaptureSource::Region, width as u32, height as u32, rgba, 0).unwrap()
    }

    #[test]
    fn scans_a_qr_code_and_ean_barcode_from_screen_pixels() {
        assert_eq!(scan(&fixture(&QR, true)).unwrap(), "Pinora offline");
        assert_eq!(scan(&fixture(&[EAN; 24], false)).unwrap(), "5901234123457");
    }

    #[test]
    fn empty_image_has_no_result_and_oversized_frames_fail_before_decoding() {
        assert!(scan(&fixture(&["0000"], false)).unwrap().is_empty());
        let mut oversized = fixture(&["0000"], false);
        oversized.width = 8193;
        assert!(working_bytes(&oversized).is_err());
        assert!(scan(&oversized).is_err());
    }
}
