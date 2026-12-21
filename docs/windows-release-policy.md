# Windows release policy

This release-only adoption uses the [Manifest workflow, section 6](https://github.com/KnowSky404/Manifest/blob/b6a1fd6f8857e8bfa564b4e92aa69079eebafa51/docs/AI_NATIVE_DEVELOPMENT_WORKFLOW.md#6-candidate-and-release-management), the [initialization standard](https://github.com/KnowSky404/Manifest/blob/b6a1fd6f8857e8bfa564b4e92aa69079eebafa51/docs/PROJECT_INITIALIZATION.md), the [base, native-Windows and distribution profiles](https://github.com/KnowSky404/Manifest/blob/b6a1fd6f8857e8bfa564b4e92aa69079eebafa51/docs/PROJECT_PROFILES.md), and the [distribution standard](https://github.com/KnowSky404/Manifest/blob/b6a1fd6f8857e8bfa564b4e92aa69079eebafa51/docs/SOFTWARE_DISTRIBUTION.md) at the same immutable revision. The existing [asset contract](distribution.md), [Windows device checklist](verification.md), and Owner approvals govern the release.

## Release unit and public contract

Pinora Native for Windows 11 x64 is the active release unit. The self-contained installer, lightweight installer and portable ZIP share one version and source commit. `PinoraVersion` in [Directory.Build.props](../apps/windows/Directory.Build.props) is the authoritative source. The app build, installer product version, ZIP build identity, GitHub tag and asset filenames derive from it. Windows numeric installer and assembly fields use the core version with a fourth zero where required. The app informational version also carries a source commit for build traceability.

The public contract includes supported Windows versions and architectures, documented capture, clipboard and output behavior, shortcut and setting semantics, readable settings and saved data, installation and in-place upgrade behavior, and the update channel and artifact naming documented here. Implementation-only .NET assemblies and test entry points are internal.

The lightweight installer requires the x64 .NET 10 Desktop Runtime. The self-contained installer and portable ZIP carry the pinned runtime. Their separate payload checks remain in force. Native macOS, Windows ARM64/x86 and Windows 10 have no release unit on this branch. The retired Tauri `v{version}` releases include historical Windows and macOS assets and stay outside the native Windows release line. This policy creates no macOS assets and changes no Scoop or Homebrew recipes.

## Version and tag rules

Use strict [SemVer 2.0.0](https://semver.org/) with canonical decimal core fields and valid ASCII prerelease and build identifiers. A numeric prerelease identifier may have any length in the SemVer comparison and may use zero as its only digit when it starts with zero. Numeric identifiers compare numerically, text compares as ASCII, and metadata does not affect precedence. The tag prefix is outside the version.

- For `0.y.z`, bump MINOR and reset PATCH for a feature, deprecation or incompatible change. Bump PATCH for compatible fixes alone. Record breaks and migration steps.
- Release `1.0.0` when the Owner first commits to a stable public contract. From `1.0.0` on, bump MAJOR for incompatibility, MINOR for compatible functionality or public deprecation, and PATCH for compatible fixes alone. Reset the lower fields on a MAJOR or MINOR bump.
- Review the complete change since the last stable baseline on the target line and apply the greatest impact. If there is no native Windows stable release on the line, record the chosen compatibility baseline explicitly. Record the bump rationale, public contract and migration impact in review. Commit labels help find changes and do not determine the bump.
- Use `windows-v{version}`. New previews use `MAJOR.MINOR.PATCH-alpha.N`, `-beta.N`, or `-rc.N`. Existing `native.N` and `pre.N` releases retain their tags and remain readable by package validation and version comparison. Previously shipped PRE updaters cannot discover the new suffixes; install the first Alpha/Beta/RC manually from the official GitHub Releases page when published. Each core field must fit .NET assembly metadata (0 through 65534). The current Windows updater stores the iteration as a signed 32-bit number. The packaging and updater contract accepts only stable or supported numeric preview forms and excludes source-version build metadata from filenames and tags. The SemVer parser still handles full metadata when comparing release history.
- All `windows-v` tags and Releases, including drafts that reserve a version, constitute one native Windows release line. The release preflight requires the candidate to outrank that line and rejects tag reuse and equal precedence even with different metadata. Previews of the same core version cannot follow its stable release. Keep historical tags and assets as published. Legacy tags outside the prefix are excluded. If a malformed tag appears inside the native prefix, stop and document an Owner-reviewed migration or exception without retagging.
- A new GitHub draft derives its title and tag from the authoritative version and records the candidate source and acceptance. There is no tracked versioned changelog on this branch. Review the draft's version, release notes and historical baseline manually before publication. Verify the published tag target, filenames, digests and channel after an authorized publication.

An isolated Windows 11 device or VM used for acceptance is PRE regardless of whether the tested version has a SemVer prerelease suffix. Ordinary CI builds and local tests are DEV evidence. A published release reaches users and requires its own authorization. A suffix alone grants neither device acceptance nor permission to publish.

## Candidate preflight and approval

The read-only commands below work against saved inputs. Supply the JSON from the exact CI run and full paginated tag and Release responses. The workflow uses `gh api --paginate --slurp` for the latter two inputs. Its history check requires both responses even when either contains an empty page. Ordinary CI validates the source and packages and runs negative tests. A normal PR can retain the current source version, since history validation is required only when proposing a new release.

~~~sh
python3 scripts/distribution.py version
python3 -m unittest discover -s scripts -p 'test_*.py'
python3 scripts/release_preflight.py candidate-attempt run.json --commit "$source" --run-id "$run"
python3 scripts/release_preflight.py verify "$assets" --commit "$source" --tag "$tag" \
  --tags tags.json --releases releases.json --checksums-sha256 "$manifest_digest"
~~~

The existing manual draft workflow on `main` continues to require `device_accepted`, an HTTPS acceptance record, and the `windows-native-release` environment. Owner approval and required review, safety and signing policy still apply. The CI run must have succeeded for the same integrated source SHA on `main` using the Windows Native CI workflow. The draft workflow downloads the matching run-attempt artifact and rechecks the exact asset set, Windows x64 executable headers, portable build identity and SHA-256 of each package. Its new digest input is the SHA-256 **of the manifest file** `SHA256SUMS` from the verified archive. Record that digest alongside the artifact, its individual hashes, source SHA, version, Windows build, install/upgrade/rollback evidence and actual device results. The digest check shows that the workflow sees the recorded bytes. The Owner still checks that the referenced evidence is real and approves the draft. Main must still point to the integrated SHA before draft creation.

The workflow only prepares a draft. Keep its existing concurrency, environment protection, credentials boundary and manual publication step. Have an independent reviewer examine the release-gate diff and negative paths before adoption. Verify the Owner environment review and repository integration settings in GitHub where applicable. A passing Windows Native CI run proves the automated checks and packaging, while native device acceptance and the privileged draft step require their own evidence.

## Adoption sequencing for the active PRE

The existing `0.8.0-pre.13` candidate is [CI artifact 17087693163](https://github.com/KnowSky404/Pinora/actions/runs/49993341250/artifacts/17087693163) from `cb53cfec13b1f9c319f788071e65e715d01f1c64`. The Owner tested that artifact and requested that the capture and annotation action labels move into tooltips, with the rest reported as OK. The Owner approved merging the policy and toolbar changes independently of publishing a release. The feedback remains attached to the original artifact.

After adoption changes `main`, the new workflow rejects the old run even if the version text is identical. A future release requires the exact integrated source, its own successful CI artifact and real Windows 11 device acceptance. Use the checksum and evidence for that artifact and obtain separate Owner authorization before any draft or publication.
