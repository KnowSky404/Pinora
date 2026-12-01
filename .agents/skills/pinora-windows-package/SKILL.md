---
name: pinora-windows-package
description: Produce and verify Pinora Windows x64 NSIS installers through GitHub Actions. Use for Pinora Windows packaging and installer verification. MicroBin delivery requires an explicit request.
---

# Pinora Windows installer

1. Identify the authorized source commit and matching version. Follow [CI and release](../../../docs/development.md#ci-与发布).
2. Build a development installer on a Windows x64 machine. For an authorized release, push the version tag from the integrated source to run **Desktop packages** in the public Pinora repository. The workflow builds Windows x64 and macOS Apple Silicon and prepares a GitHub Release draft.
3. Record the source SHA for each build. For a release, verify the Windows x64 job and its startup smoke check. Confirm the release installer is named `Pinora-<full-version>-windows-x64-setup.exe`, including the prerelease suffix when present. Verify the installer size and SHA-256 and retain the checksum, any available CI run URL and device acceptance evidence.
4. For requested MicroBin delivery, use the `microbin-admin-upload` skill. Upload only the selected installer and verify downloaded bytes. Report the CI run, package architecture, signing and device acceptance separately.
