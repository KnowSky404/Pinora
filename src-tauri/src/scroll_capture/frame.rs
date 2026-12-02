use pinora_core::{
    capture::{validate_image_size, verify_display_layout, CaptureEngine, Display},
    composition::compose_snapshots,
    selection::Rect,
};

use crate::platform::{self, NativeCapture, ScrollTarget};

pub(super) struct LiveRegion<'a> {
    area: Rect,
    display: &'a Display,
    displays: &'a [Display],
    token: u64,
    target: ScrollTarget,
}

impl<'a> LiveRegion<'a> {
    pub(super) fn new(area: Rect, displays: &'a [Display], token: u64) -> Result<Self, String> {
        let mut matches = displays.iter().filter(|display| {
            Rect {
                x: i64::from(display.x),
                y: i64::from(display.y),
                width: display.width,
                height: display.height,
            }
            .contains_rect(area)
        });
        let display = matches
            .next()
            .filter(|_| matches.next().is_none())
            .ok_or("请在单个显示器内重新框选滚动截图区域。")?;
        verify_display_layout(&NativeCapture, displays, token)?;
        let target = platform::scroll_target(area)?;
        Ok(Self {
            area,
            display,
            displays,
            token,
            target,
        })
    }

    pub(super) fn display(&self) -> &Display {
        self.display
    }

    pub(super) fn verify(&self) -> Result<(), String> {
        verify_display_layout(&NativeCapture, self.displays, self.token)?;
        if platform::scroll_target(self.area)? != self.target {
            return Err("目标窗口已移动、调整大小或被其他窗口替换。".into());
        }
        Ok(())
    }

    pub(super) fn sample(&self, retained: u64) -> Result<(u32, u32, Vec<u8>), String> {
        self.verify()?;
        let display = self.display();
        let snapshot = NativeCapture.capture_display(display.id, retained)?;
        self.verify()?;
        validate_image_size(snapshot.width, snapshot.height).map_err(str::to_owned)?;
        let (plan, pixels) = compose_snapshots(
            std::slice::from_ref(display),
            vec![snapshot],
            [self.area.x, self.area.y],
            [
                self.area.x + i64::from(self.area.width),
                self.area.y + i64::from(self.area.height),
            ],
            retained,
        )
        .map_err(str::to_owned)?;
        Ok((plan.width, plan.height, pixels))
    }
}
