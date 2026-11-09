use pinora_core::window::PreviewWindow;

pub struct TauriPreview(pub tauri::WebviewWindow);

impl PreviewWindow for TauriPreview {
    fn set_on_top(&self, on_top: bool) -> Result<(), String> {
        self.0
            .set_always_on_top(on_top)
            .map_err(|error| error.to_string())
    }
}
