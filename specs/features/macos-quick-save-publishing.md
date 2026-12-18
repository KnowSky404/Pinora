# MP-03: No-replace quick-save publishing

C1/R2 slice of [macOS behavioral parity](macos-windows-parity.md) and [portable quick-save names](macos-quick-save-naming.md). Own the file publisher and synthetic tests only. An eventual UI caller selects the output directory, encodes its selection, and invokes the publisher away from UI work. The publisher neither discovers nor creates a destination folder, nor modifies settings, existing files, clipboard, or capture state.

| Functional requirement | DP1: anchored directory and private stage | DP2: complete, flushed file before publication | DP3: atomic no-replace link and bounded retry |
| --- | --- | --- | --- |
| FR1: Stage only inside the chosen existing directory | X | 0 | 0 |
| FR2: No partial result if validation, write, sync or pre-commit cancellation fails | X | X | 0 |
| FR3: Never replace any destination entry, including a concurrent writer's file | X | X | X |

1. Require a local file URL and a valid single-component name template before writes; reject a final-component destination symlink. Open and hold the chosen directory descriptor. Before staging, require that its inode is owned by the effective user and not writable by its group or others, even on sticky directories. On macOS also require a local volume with ownership enabled and an absent or deny-only extended ACL; refuse unknown ACLs or ACL grants, rather than assuming mode bits are sufficient. Intermediate symlinks in a user-selected path are allowed.
2. Create a uniquely named 0700 staging directory and a 0600 file. Stream all bytes, retry interruption where appropriate, and flush before use. Remove only this invocation's stage and file on return; cleanup is best-effort if the directory is no longer writable.
3. Within the anchored directory, use POSIX `linkat` to publish a single complete file. An existing entry is atomically refused by the filesystem; retry the next name only for that condition. Cancellation before a link produces no output; once a link succeeds report success rather than deleting a visible file. The supplied timestamp, timezone and format stay fixed.
4. Filesystems without hard-link support fail without falling back to a replace-capable operation. The guarantee is for supported local filesystems under normal operation; this does not claim crash-durable directory entries or protection against file authorities changing during the operation, another process running as the same user, administrative tampering, or filesystems that do not honor POSIX protections. Shared folders and volumes without ownership support should use an explicitly selected private output folder instead; do not relax existing folder permissions.

A same-volume hard link avoids a non-atomic exists/write pair, handwritten locking or a file-format dependency. Tests exercise complete writes, suffixes across existing file/directory/symlink entries, overlapping publishers, rejection of a symlink or shared-writable directory, Darwin ACL allow/deny behavior, cancellation cleanup, and exhaustion without replacement. Run `swift test --package-path apps/macos --filter QuickSavePublisherTests` on macOS. Portable Linux fixture results cover the shared logic, not APFS or macOS integration.

References: [Apple descriptor ACL manual](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man3/acl_get_fd.3.html), [Apple link manual](https://developer.apple.com/library/archive/documentation/System/Conceptual/ManPages_iPhoneOS/man2/link.2.html), Windows `CaptureOutput.QuickSave` and `QuickSaveTests`.

## Explicit capture integration

| Functional requirement | DP1: explicit quick-save action and session folder | DP2: timestamp name and atomic no-replace publication | DP3: current capture lifetime |
| --- | --- | --- | --- |
| FR1. Choose a private local destination without a standing grant | X | 0 | 0 |
| FR2. Publish one PNG without replacing an existing file | X | X | 0 |
| FR3. Cancel stale requests before publication where possible | X | X | X |

Single-display toolbar and the across-display/annotation output dialog offer a distinct Quick Save PNG action. A folder is explicitly chosen and reused only for the current app session. There is no implicit Downloads default, persistent permission or automatic output. Ordinary Save still uses its existing explicit PNG/JPEG destination panel. The app cancels the background writer on display changes or termination; an output already atomically linked cannot be un-published. A failing destination is cleared, and the user can choose another one. Configurable patterns, format preferences, and a persistent user-selected directory are separate parity work.
