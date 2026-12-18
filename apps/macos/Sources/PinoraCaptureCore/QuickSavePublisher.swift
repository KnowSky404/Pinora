import Foundation
#if canImport(Darwin)
import Darwin
#elseif canImport(Glibc)
import Glibc
#endif

/// Publishes encoded bytes as a new file in an existing, explicitly selected directory.
public enum QuickSavePublisher {
    public enum Operation: String, Equatable, Sendable {
        case openDirectory, inspectDirectory, createStage, openStage, createFile, writeFile, syncFile, linkFile
    }

    public enum Failure: Error, Equatable {
        case invalidDirectory
        case unsafeDirectory
        case emptyOutput
        case namesExhausted
        case system(Operation, Int32)
    }

    /// Existing entries are never replaced. A cancellation after the file is linked does not undo the save.
    public static func publish(
        _ data: Data, to directory: URL, pattern: String = QuickSaveName.defaultPattern,
        at date: Date, timeZone: TimeZone = .current, format: QuickSaveName.Format = .png
    ) throws -> URL {
        try publish(data, to: directory, pattern: pattern, at: date, timeZone: timeZone, format: format,
                    checkCancellation: { try Task.checkCancellation() })
    }

    static func publish(
        _ data: Data, to directory: URL, pattern: String, at date: Date, timeZone: TimeZone,
        format: QuickSaveName.Format, checkCancellation: () throws -> Void
    ) throws -> URL {
        try checkCancellation()
        guard !data.isEmpty else { throw Failure.emptyOutput }
        let host = directory.host?.lowercased() ?? ""
        guard directory.isFileURL, host.isEmpty || host == "localhost" else {
            throw Failure.invalidDirectory
        }
        var path = directory.path
        guard path.hasPrefix("/"), !path.utf8.contains(0) else { throw Failure.invalidDirectory }
        // A trailing slash may otherwise force symlink resolution despite O_NOFOLLOW.
        while path.count > 1 && path.hasSuffix("/") { path.removeLast() }

        // Validate the template at its longest sequence before creating temporary filesystem entries.
        _ = try QuickSaveName.render(pattern, at: date, timeZone: timeZone, format: format,
                                     sequence: QuickSaveName.maximumSequence)
        let directoryFlags = O_RDONLY | O_DIRECTORY | O_CLOEXEC | O_NOFOLLOW
        guard let directoryFD = URL(fileURLWithPath: path, isDirectory: false).withUnsafeFileSystemRepresentation({ name in
            name.map { open($0, directoryFlags) }
        }) else { throw Failure.invalidDirectory }
        guard directoryFD >= 0 else { throw Failure.system(.openDirectory, errno) }
        defer { _ = close(directoryFD) }
        try verifyPrivateDirectory(directoryFD)

        let stage = ".pinora-\(UUID().uuidString).tmp"
        guard mkdirat(directoryFD, stage, mode_t(0o700)) == 0 else { throw Failure.system(.createStage, errno) }
        defer { _ = unlinkat(directoryFD, stage, AT_REMOVEDIR) }
        let stageFD = openat(directoryFD, stage, directoryFlags)
        guard stageFD >= 0 else { throw Failure.system(.openStage, errno) }
        defer { _ = close(stageFD) }

        let temporary = "image"
        let fileFD = openat(stageFD, temporary, O_WRONLY | O_CREAT | O_EXCL | O_CLOEXEC | O_NOFOLLOW, mode_t(0o600))
        guard fileFD >= 0 else { throw Failure.system(.createFile, errno) }
        defer { _ = unlinkat(stageFD, temporary, 0) }
        defer { _ = close(fileFD) }

        try writeAll(data, to: fileFD, checkCancellation: checkCancellation)
        while fsync(fileFD) != 0 {
            let code = errno
            guard code == EINTR else { throw Failure.system(.syncFile, code) }
        }

        for sequence in 1...QuickSaveName.maximumSequence {
            let name = try QuickSaveName.render(pattern, at: date, timeZone: timeZone, format: format, sequence: sequence)
            try checkCancellation()
            if linkat(stageFD, temporary, directoryFD, name, 0) == 0 {
                return directory.appendingPathComponent(name, isDirectory: false)
            }
            let code = errno
            guard code == EEXIST else { throw Failure.system(.linkFile, code) }
        }
        throw Failure.namesExhausted
    }

    private static func verifyPrivateDirectory(_ fd: Int32) throws {
        var status = stat()
        guard fstat(fd, &status) == 0 else { throw Failure.system(.inspectDirectory, errno) }
        guard status.st_uid == geteuid(), status.st_mode & 0o022 == 0 else { throw Failure.unsafeDirectory }

        #if canImport(Darwin)
        var volume = statfs()
        guard fstatfs(fd, &volume) == 0 else { throw Failure.system(.inspectDirectory, errno) }
        guard volume.f_flags & UInt32(MNT_LOCAL) != 0,
              volume.f_flags & UInt32(MNT_IGNORE_OWNERSHIP) == 0 else { throw Failure.unsafeDirectory }

        // Darwin extended ACLs can grant mutation independently of the POSIX mode.
        // Deny-only ACLs (for example a Finder protection against deleting the folder) do not grant access.
        guard let acl = acl_get_fd_np(fd, ACL_TYPE_EXTENDED) else {
            let code = errno
            if code == ENOENT { return } // Darwin Libc reports an absent descriptor ACL as ENOENT.
            throw Failure.system(.inspectDirectory, code)
        }
        defer { _ = acl_free(UnsafeMutableRawPointer(acl)) }
        guard acl_valid(acl) == 0 else { throw Failure.system(.inspectDirectory, errno) }
        var entry: acl_entry_t?
        var index = ACL_FIRST_ENTRY
        while acl_get_entry(acl, Int32(index.rawValue), &entry) == 0 {
            guard let entry else { throw Failure.unsafeDirectory }
            var tag = ACL_UNDEFINED_TAG
            guard acl_get_tag_type(entry, &tag) == 0 else { throw Failure.system(.inspectDirectory, errno) }
            guard tag == ACL_EXTENDED_DENY else { throw Failure.unsafeDirectory }
            index = ACL_NEXT_ENTRY
        }
        // For a valid ACL, Darwin Libc terminates iteration with EINVAL.
        let code = errno
        guard code == EINVAL else { throw Failure.system(.inspectDirectory, code) }
        #endif
    }

    private static func writeAll(_ data: Data, to file: Int32, checkCancellation: () throws -> Void) throws {
        try data.withUnsafeBytes { buffer in
            guard let firstByte = buffer.baseAddress else { throw Failure.emptyOutput }
            var offset = 0
            while offset < buffer.count {
                try checkCancellation()
                let count = write(file, firstByte.advanced(by: offset), min(buffer.count - offset, 1_048_576))
                if count > 0 {
                    offset += count
                } else if count == 0 {
                    throw Failure.system(.writeFile, EIO)
                } else {
                    let code = errno
                    guard code == EINTR else { throw Failure.system(.writeFile, code) }
                }
            }
        }
    }
}
