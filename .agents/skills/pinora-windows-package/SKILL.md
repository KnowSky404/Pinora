---
name: pinora-windows-package
description: Build and verify a Windows x64 NSIS installer for Pinora, with optional MicroBin delivery when the user explicitly requests it. Use for Pinora Windows installer packaging, rebuilds, and installer verification; not for macOS packages or automatic publication.
---

# Pinora Windows installer

Build the requested Pinora source into a Windows x64 NSIS installer and preserve evidence of the exact inputs and checks. Upload only when the user requests delivery. Do not automatically push Git refs, create a release or tag, or deploy as a side effect of a local build; if a remote runner is needed, follow the user's existing authorization and repository rules.

## Choose and prepare the source

1. Locate the Pinora worktree, read its `AGENTS.md` instructions and current packaging configuration, and inspect `git status --short --branch`, `git rev-parse HEAD`, `src-tauri/tauri.conf.json`, `package.json`, `bun.lock`, and `rust-toolchain.toml`. Record the source commit and any included working-tree changes; do not reset, stash, clean, overwrite user work, or silently build an older commit. A clone of `HEAD` omits uncommitted files: if those are part of the requested build, include them deliberately in an isolated copy and record how they were included.
2. Follow the current workspace's process-artifact policy. Use the remote artifact base configured for the development machine: verify the mount, free space and write/rename I/O; make a private `mktemp -d` under `tmp/pinora/`, set `TMPDIR`, `TMP`, and `TEMP`, and use `worktrees/pinora/` for any disposable checkout. Put the final installer and build/verification reports under a unique `artifacts/pinora/` directory. Never silently fall back to a local path when remote storage is unavailable.
3. Prefer a suitable existing Windows native build environment and the repository's documented Tauri build (`bun run tauri build --ci --target x86_64-pc-windows-msvc --bundles nsis -- --locked`). Respect the pinned Bun/Rust versions, locked dependencies, and task-specific build/output/cache directories. Use a private GitHub Actions runner or push only when the user's task authorizes that action. For the existing Linux ARM64 VPS cross-toolchain, follow [references/linux-cross.md](references/linux-cross.md).

## Verify and deliver

- Require a successful build and take the installer from that build's isolated output, not a previous `target` directory. Record the exact source identity, build method, target, installer size and SHA-256. Run the relevant frontend tests and report the actual result; a cross-build does not run Windows tests.
- Test the NSIS archive with a `7z` build that supports the `Nsis` format, extract `pinora.exe`, and byte-compare it with the executable just built. Check the program's PE machine type is `IMAGE_FILE_MACHINE_AMD64`; the NSIS loader itself may be 32-bit. Save the test, checksum and extraction evidence. If a check fails, do not publish that installer.
- When the user explicitly requests MicroBin, apply the existing `microbin-admin-upload` skill, reusing existing credentials without printing them. Upload only the selected installer; preserve its receipt, verify the downloaded bytes against the local SHA-256, and check an unauthenticated download if the link is intended to work without a session. Respect requested privacy and expiry; otherwise use that skill's `unlisted` / `1week` defaults. Do not re-upload after an ambiguous POST result; use its receipt and `--verify-only` recovery.
- Return the download link when applicable, source identity, Windows architecture, size, hash, expiry, and meaningful validation. State whether the installer is signed, whether the build was native or cross-compiled, and whether Windows installation/startup or real screenshot behavior was actually tested. After verifying the uploaded installer by downloading it and comparing bytes or SHA-256, remove this task's disposable build target, frontend/dependency copies, NSIS staging and extraction directories, and downloaded verification copy. Keep the final installer, checksum, report and verification logs, as well as shared toolchains and caches.
