use pinora_core::{capture::CapturedImage, ocr::OcrResult};

#[cfg(target_os = "windows")]
pub fn recognize_text(image: &CapturedImage) -> Result<OcrResult, String> {
    use pinora_core::ocr::{normalize_windows_line, pixel_bounds, TextFragment};
    use windows::{
        Graphics::Imaging::{BitmapAlphaMode, BitmapPixelFormat, SoftwareBitmap},
        Media::Ocr::OcrEngine,
        Storage::Streams::DataWriter,
    };
    let run = || -> windows::core::Result<OcrResult> {
        let engine = OcrEngine::TryCreateFromUserProfileLanguages()?;
        let maximum = OcrEngine::MaxImageDimension()?;
        if image.width > maximum || image.height > maximum {
            return Err(windows::core::Error::new(
                windows::core::HRESULT(0x80070057_u32 as i32),
                format!("系统 OCR 最长边为 {maximum} 像素，请分块截图。"),
            ));
        }
        let mut rgba = image::load_from_memory_with_format(&image.png, image::ImageFormat::Png)
            .map_err(|_| windows::core::Error::from(windows::core::HRESULT(0x80070057_u32 as i32)))?
            .into_rgba8()
            .into_raw();
        for pixel in rgba.chunks_exact_mut(4) {
            let alpha = u32::from(pixel[3]);
            for channel in &mut pixel[..3] {
                *channel = ((u32::from(*channel) * alpha + 255 * (255 - alpha) + 127) / 255) as u8;
            }
            pixel.swap(0, 2);
            pixel[3] = 255;
        }
        let writer = DataWriter::new()?;
        writer.WriteBytes(&rgba)?;
        let bitmap = SoftwareBitmap::CreateWithAlpha(
            BitmapPixelFormat::Bgra8,
            image.width as i32,
            image.height as i32,
            BitmapAlphaMode::Ignore,
        )?;
        bitmap.CopyFromBuffer(&writer.DetachBuffer()?)?;
        let result = engine.RecognizeAsync(&bitmap)?.join()?;
        let language = engine.RecognizerLanguage()?.LanguageTag()?.to_string();
        let mut fragments = Vec::new();
        let mut lines = Vec::new();
        for line in result.Lines()? {
            lines.push(normalize_windows_line(&line.Text()?.to_string()));
            for word in line.Words()? {
                let rect = word.BoundingRect()?;
                if let Some(bounds) = pixel_bounds(
                    [
                        f64::from(rect.X),
                        f64::from(rect.Y),
                        f64::from(rect.Width),
                        f64::from(rect.Height),
                    ],
                    image.width,
                    image.height,
                ) {
                    fragments.push(TextFragment {
                        text: word.Text()?.to_string(),
                        bounds,
                        confidence: None,
                        language: Some(language.clone()),
                    });
                    if fragments.len() > 4096 {
                        return Err(windows::core::Error::new(
                            windows::core::HRESULT(0x80070057_u32 as i32),
                            "识别内容过多，请分块截图。",
                        ));
                    }
                }
            }
        }
        Ok(OcrResult {
            text: lines.join("\n").trim().to_owned(),
            fragments,
            language: Some(language),
        })
    };
    run().map_err(|error| {
        format!("系统离线 OCR 失败：{error}。请确认 Windows 设置中已安装所需语言的文字识别组件。")
    })
}

#[cfg(target_os = "macos")]
pub fn recognize_text(image: &CapturedImage) -> Result<OcrResult, String> {
    use objc2::{rc::autoreleasepool, sel, AnyThread, ClassType};
    use objc2_foundation::{NSArray, NSData, NSDictionary, NSObjectProtocol};
    use objc2_vision::{
        VNImageRequestHandler, VNRecognizeTextRequest, VNRequest, VNRequestTextRecognitionLevel,
    };
    use pinora_core::ocr::{pixel_bounds, TextFragment};
    autoreleasepool(|_| {
        let request = VNRecognizeTextRequest::new();
        request.setRecognitionLevel(VNRequestTextRecognitionLevel::Accurate);
        // Automatic language detection is only available on macOS 13+.
        if request.respondsToSelector(sel!(setAutomaticallyDetectsLanguage:)) {
            request.setAutomaticallyDetectsLanguage(true);
        } else {
            // SAFETY: this language query is available since macOS 12, below our 12.3 minimum.
            let supported = unsafe { request.supportedRecognitionLanguagesAndReturnError() }
                .map_err(|error| format!("无法读取系统识别语言：{error}"))?;
            let selected = supported
                .iter()
                .filter(|language| {
                    matches!(
                        language.to_string().as_str(),
                        "zh-Hans" | "zh-Hant" | "en-US"
                    )
                })
                .collect::<Vec<_>>();
            if !selected.is_empty() {
                request.setRecognitionLanguages(&NSArray::from_retained_slice(&selected));
            }
        }
        let data = NSData::with_bytes(&image.png);
        let handler = VNImageRequestHandler::initWithData_options(
            VNImageRequestHandler::alloc(),
            &data,
            &NSDictionary::new(),
        );
        let requests = NSArray::<VNRequest>::from_slice(&[request.as_super().as_super()]);
        handler
            .performRequests_error(&requests)
            .map_err(|error| format!("系统离线 OCR 失败：{error}"))?;
        let mut fragments = Vec::new();
        if let Some(observations) = request.results() {
            for observation in observations.iter() {
                if let Some(text) = observation.topCandidates(1).firstObject() {
                    // SAFETY: Vision supplies a retained rectangular observation, normalized bottom-left coordinates.
                    let r = unsafe { observation.boundingBox() };
                    if let Some(bounds) = pixel_bounds(
                        [
                            r.origin.x * f64::from(image.width),
                            (1.0 - r.origin.y - r.size.height) * f64::from(image.height),
                            r.size.width * f64::from(image.width),
                            r.size.height * f64::from(image.height),
                        ],
                        image.width,
                        image.height,
                    ) {
                        fragments.push(TextFragment {
                            text: text.string().to_string(),
                            bounds,
                            confidence: Some(text.confidence()),
                            language: None,
                        });
                        if fragments.len() > 4096 {
                            return Err("识别内容过多，请分块截图。".into());
                        }
                    }
                }
            }
        }
        Ok(OcrResult {
            text: fragments
                .iter()
                .map(|f| f.text.as_str())
                .collect::<Vec<_>>()
                .join("\n"),
            fragments,
            language: None,
        })
    })
}

#[cfg(not(any(target_os = "windows", target_os = "macos")))]
pub fn recognize_text(_: &CapturedImage) -> Result<OcrResult, String> {
    Err("系统离线 OCR 仅支持 Windows 和 macOS。".into())
}
