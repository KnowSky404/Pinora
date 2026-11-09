fn main() {
    tauri_build::try_build(tauri_build::Attributes::new().app_manifest(
        tauri_build::AppManifest::new().commands(&[
            "list_displays",
            "capture_display",
            "capture_desktop",
            "set_preview_on_top",
            "clear_preview",
            "copy_preview",
            "save_preview",
        ]),
    ))
    .expect("Failed to build Pinora application manifest");
}
