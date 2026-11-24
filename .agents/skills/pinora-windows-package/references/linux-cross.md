# Linux ARM64 to Windows x64

This route was used on 2026-11-10; verify every path and tool version before reuse. It is a cross-build, not Windows runtime acceptance. Prefer an existing native Windows environment when available. The checkout, temporary files and output must belong to the current task, not the previous run.

## Existing toolchain

A project cache may contain:

```text
$PINORA_TOOL_CACHE/
├── cargo/                       # CARGO_HOME, registry and rustup shims
├── rustup/                      # RUSTUP_HOME; Rust 1.93 and Windows x64 target
├── bun/                         # cached dependency installations
└── windows-cross/      # cargo-xwin, LLVM 18, NSIS, SDK and target cache
```

The last successful build used Bun 1.4.3 and cargo-xwin 0.23.1. Treat the directory name and versions as observations, not promises: check the repository pins, installed target, executable versions, xwin SDK, and enough disk space. If cached `node_modules` are reused, first byte-compare the checkout's `bun.lock`, `package.json`, and `bunfig.toml` with the installation's manifests; otherwise install locked dependencies in an isolated checkout with a remote task cache.

Example environment, with `PINORA_TOOL_CACHE` set to the machine's tool cache, `TASK_REPO`, `TASK_TMP`, and `TASK_ARTIFACTS` set to this task's directories and `TASK_TOOL` set only after verifying the tool directory:

```sh
export TMPDIR="$TASK_TMP" TMP="$TASK_TMP" TEMP="$TASK_TMP"
export CARGO_HOME="$PINORA_TOOL_CACHE/cargo"
export RUSTUP_HOME="$PINORA_TOOL_CACHE/rustup"
export XWIN_CACHE_DIR="$TASK_TOOL/xwin" XDG_CACHE_HOME="$TASK_TMP/cache"
export LD_LIBRARY_PATH="$TASK_TOOL/tools/usr/lib/aarch64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
export PATH="$TASK_TMP/bin:$TASK_TOOL/bin:$TASK_TOOL/tools/usr/lib/llvm-18/bin:$TASK_TOOL/tools/usr/bin:$CARGO_HOME/bin:$PATH"
export CARGO_TARGET_DIR="$TASK_TMP/build-target"
```

Prefer the task-specific target above. The existing `$TASK_TOOL/target` is a **shared build cache**, not the task's release artifact directory: reuse it only after verifying its ownership, trust, free space and absence of competing builds. A reused target can contain a prior `pinora.exe`; only copy it after the current build succeeds, and preserve previous release evidence separately. Do not run `cargo clean` or delete the shared SDK/tool/cache.

A cloned checkout on the root-squashed NFS mount may require Git's `safe.directory` for that exact checkout. Pass it to individual commands or set per-process `GIT_CONFIG_COUNT` / `GIT_CONFIG_KEY_0=safe.directory` / `GIT_CONFIG_VALUE_0="$TASK_REPO"`; do not change global Git configuration.

## Build and bundle

Keep Tauri's frontend path and build command relative because Tauri embeds its configuration in the executable. If build output needs a separate task directory, link the disposable checkout's `dist` to that directory and keep the configured `../dist`. Direct Vite/Vitest caches to task-local directories too. Remap absolute Rust source, Cargo registry, and toolchain paths through `--remap-path-prefix`. The existing Vite config can be imported by a small task-local override that sets `cacheDir`; check the current config's shape before assuming it exports an object. Run the checkout's frontend tests and then:

```sh
bun run tauri build --runner cargo-xwin --target x86_64-pc-windows-msvc \
  --no-bundle --ci --config "$TASK_TMP/tauri-build.json" -- --locked
```

After success, copy `$CARGO_TARGET_DIR/x86_64-pc-windows-msvc/release/pinora.exe` into the same relative path below a **new** `$TASK_TMP/bundle-target` and compare the bytes. This prevents bundling from overwriting a prior installer in a reused target directory. Set `CARGO_TARGET_DIR="$TASK_TMP/bundle-target"` for the following bundle command.

Tauri's Linux-host bundle setup may panic with `Can't detect any appindicator library` even for a Windows target. The prior working packaging-only workaround was a task-local `pkg-config` symlink to `$TASK_TOOL/tools/usr/bin/pkgconf` and `PKG_CONFIG_PATH="$TASK_TOOL/packaging-pkgconfig"`; verify `pkg-config --modversion ayatana-appindicator3-0.1` before retrying. This metadata only satisfies the Linux-host bundler check; it is not evidence of a Linux build or installed appindicator library.

The native Linux `makensis` requires its NSIS resource directory, but Tauri clears `NSISDIR`. Create a private `$TASK_TMP/bin/makensis` wrapper with these contents and make it executable:

```sh
#!/bin/sh
export NSISDIR="${PINORA_NSIS_SHARE:?}"
exec "${PINORA_NSIS_BIN:?}" "$@"
```

Set `PINORA_NSIS_SHARE="$TASK_TOOL/tools/usr/share/nsis"` and `PINORA_NSIS_BIN="$TASK_TOOL/tools/usr/bin/makensis"`. Then bundle:

```sh
bun run tauri bundle --target x86_64-pc-windows-msvc --bundles nsis \
  --no-binary-patching --no-sign --ci --config "$TASK_TMP/tauri-build.json"
```

The last run required `--no-binary-patching` on the cross host and was unsigned. That flag skips bundle-type updater metadata; assess its relevance if Pinora later adds an updater or multiple Windows bundle types. The CLI can fetch its NSIS helper and validates its hash; keep downloads in the task cache. Report errors rather than using any previous successful executable or installer.

## Installer inspection

Use `llvm-readobj --file-headers` on the newly built `pinora.exe` and verify x86-64 / Windows GUI. Use full `7z`, not necessarily `7za`: the tested `7za` lacked NSIS support. Run `7z t` on the new installer, extract its `pinora.exe` into the task directory, and `cmp` it with the just-built binary; compute and record `sha256sum` of the installer. Scan the installer and extracted payload for build-machine paths in ASCII and UTF-16 before publication. If no NSIS-capable 7z is available, use an authenticated OS package or another trusted existing tool in the task directory rather than modifying global tools. On root-squashed NFS, a Debian package can be unpacked without changing ownership using `dpkg-deb --fsys-tarfile ... | tar --no-same-owner -x -C ...`.

The previous validation only demonstrated an ARM64 Linux cross-build, archive integrity, and byte-matched download. It did not demonstrate signed binaries, a native Windows build, installer execution, Windows UI, shortcuts, clipboard, or capture behavior. Keep those evidence boundaries separate on each run.
