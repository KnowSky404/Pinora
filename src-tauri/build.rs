fn main() {
    tauri_build::try_build(tauri_build::Attributes::new().app_manifest(
        tauri_build::AppManifest::new().commands(&[
            "list_displays",
            "capture_display",
            "capture_desktop",
            "capture_region",
            "set_preview_on_top",
            "clear_preview",
            "copy_preview",
            "save_preview",
            "selection_init",
            "selection_ready",
            "selection_finish",
            "runtime_status",
            "hide_main",
            "external_capture_failed",
            "exit_app",
            "get_settings",
            "save_settings",
        ]),
    ))
    .expect("Failed to build Pinora application manifest");
}
