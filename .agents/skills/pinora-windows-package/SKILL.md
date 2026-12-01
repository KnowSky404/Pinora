---
name: pinora-windows-package
description: Produce and verify Pinora Windows x64 NSIS installers through GitHub Actions. Use for Pinora Windows packaging and installer verification. MicroBin delivery requires an explicit request.
---

# Pinora Windows installer

1. Identify the authorized source commit and matching version. Follow [CI and release](../../../docs/development.md#ci-与发布).
2. Use the **Desktop packages** workflow in the public Pinora repository. Dispatch it on the selected branch with `windows_only` checked for a Windows preview. A release tag builds Windows x64 and macOS Apple Silicon and prepares a GitHub Release draft.
3. Verify the run's source SHA and the Windows x64 job, including its startup smoke check. Confirm the installer is named `Pinora-<full-version>-windows-x64-setup.exe`, including the prerelease suffix when present. Verify the downloaded installer size and SHA-256, and retain the run URL, checksum and any device acceptance evidence in the task's artifact directory.
4. For requested MicroBin delivery, use the `microbin-admin-upload` skill. Upload only the selected installer and verify downloaded bytes. Report the CI run, package architecture, signing and device acceptance separately.
