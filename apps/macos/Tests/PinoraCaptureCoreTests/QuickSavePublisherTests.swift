import Dispatch
import Foundation
import XCTest
@testable import PinoraCaptureCore

final class QuickSavePublisherTests: XCTestCase {
    private let stamp = Date(timeIntervalSince1970: 1_794_589_445)
    private let utc = TimeZone(secondsFromGMT: 0)!

    func testPublishesBytesAndPreservesExistingFileDirectoryAndSymlink() throws {
        try inTemporaryDirectory { directory in
            let first = directory.appendingPathComponent("plain.jpg")
            try Data("previous".utf8).write(to: first)
            try FileManager.default.createDirectory(at: directory.appendingPathComponent("plain-1.jpg"),
                                                    withIntermediateDirectories: false)
            let linkTarget = directory.appendingPathComponent("untouched")
            try FileManager.default.createSymbolicLink(at: directory.appendingPathComponent("plain-2.jpg"),
                                                       withDestinationURL: linkTarget)
            let payload = Data(repeating: 0xab, count: 1_200_000)
            let saved = try QuickSavePublisher.publish(payload, to: directory, pattern: "plain",
                                                       at: stamp, timeZone: utc, format: .jpeg)
            XCTAssertEqual(saved.lastPathComponent, "plain-3.jpg")
            XCTAssertEqual(try Data(contentsOf: saved), payload)
            XCTAssertEqual(try Data(contentsOf: first), Data("previous".utf8))
            XCTAssertFalse(FileManager.default.fileExists(atPath: linkTarget.path))
            XCTAssertEqual(Set(try names(in: directory)), ["plain.jpg", "plain-1.jpg", "plain-2.jpg", "plain-3.jpg"])
            let attributes = try FileManager.default.attributesOfItem(atPath: saved.path)
            let permissions = try XCTUnwrap(attributes[.posixPermissions] as? NSNumber)
            XCTAssertEqual(permissions.intValue & 0o077, 0)
        }
    }

    func testConcurrentPublishersClaimDistinctNamesWithoutOverwriting() throws {
        try inTemporaryDirectory { directory in
            let capturedDate = stamp
            let zone = utc
            let results = Results()
            DispatchQueue.concurrentPerform(iterations: 12) { index in
                let result = Result {
                    try QuickSavePublisher.publish(Data([UInt8(index)]), to: directory, pattern: "shot_$seq$",
                                                   at: capturedDate, timeZone: zone)
                }
                results.record(index, result: result)
            }
            let snapshot = results.snapshot()
            XCTAssertEqual(snapshot.count, 12)
            let paths = try snapshot.map { entry -> URL in
                let (index, result) = entry
                let url = try result.get()
                XCTAssertEqual(try Data(contentsOf: url), Data([UInt8(index)]))
                return url
            }
            XCTAssertEqual(Set(paths).count, 12)
            XCTAssertEqual(Set(try names(in: directory)),
                           Set((1...12).map { i in "shot_\(String(format: "%03d", i)).png" }))
        }
    }

    func testCancellationBeforeCommitAndInvalidInputsLeaveNoEntries() throws {
        try inTemporaryDirectory { directory in
            for (bytes, pattern) in [(Data(), "plain"), (Data([1]), "../outside")] {
                XCTAssertThrowsError(try QuickSavePublisher.publish(bytes, to: directory, pattern: pattern,
                                                                    at: stamp, timeZone: utc))
            }
            var remoteFile = URLComponents()
            remoteFile.scheme = "file"
            remoteFile.host = "example.invalid"
            remoteFile.path = directory.path
            XCTAssertThrowsError(try QuickSavePublisher.publish(
                Data([1]), to: XCTUnwrap(remoteFile.url), pattern: "plain", at: stamp, timeZone: utc
            )) { error in
                XCTAssertEqual(error as? QuickSavePublisher.Failure, .invalidDirectory)
            }
            var checks = 0
            XCTAssertThrowsError(try QuickSavePublisher.publish(
                Data([42]), to: directory, pattern: "plain", at: stamp, timeZone: utc, format: .png,
                checkCancellation: {
                    checks += 1
                    if checks == 3 { throw CancellationError() }
                }
            )) { error in
                XCTAssertTrue(error is CancellationError)
            }
            XCTAssertEqual(checks, 3)
            XCTAssertTrue(try names(in: directory).isEmpty)
        }
    }

    func testRefusesSymlinkDestinationAndKeepsActualDirectoryEmpty() throws {
        try inTemporaryDirectory { parent in
            let target = parent.appendingPathComponent("actual", isDirectory: true)
            try FileManager.default.createDirectory(at: target, withIntermediateDirectories: false)
            let symlink = parent.appendingPathComponent("alias", isDirectory: true)
            try FileManager.default.createSymbolicLink(at: symlink, withDestinationURL: target)
            XCTAssertThrowsError(try QuickSavePublisher.publish(Data([1]), to: symlink, pattern: "plain",
                                                                at: stamp, timeZone: utc))
            XCTAssertTrue(try names(in: target).isEmpty)
            XCTAssertEqual(Set(try names(in: parent)), ["actual", "alias"])
        }
    }

    func testRefusesGroupOrOtherWritableDirectoryBeforeStaging() throws {
        try inTemporaryDirectory { parent in
            for permissions in [0o720, 0o702, 0o1777] {
                let directory = parent.appendingPathComponent(String(permissions), isDirectory: true)
                try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
                try FileManager.default.setAttributes([.posixPermissions: permissions], ofItemAtPath: directory.path)
                XCTAssertThrowsError(try QuickSavePublisher.publish(Data([1]), to: directory, pattern: "plain",
                                                                     at: stamp, timeZone: utc)) { error in
                    XCTAssertEqual(error as? QuickSavePublisher.Failure, .unsafeDirectory)
                }
                XCTAssertTrue(try names(in: directory).isEmpty)
            }
        }
    }

    #if canImport(Darwin)
    func testRejectsGrantACLButAcceptsDenyOnlyACL() throws {
        try inTemporaryDirectory { directory in
            try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: directory.path)
            try chmodACL(["+a", "everyone allow add_subdirectory,delete_child"], for: directory)
            defer { try? chmodACL(["-N"], for: directory) }
            XCTAssertThrowsError(try QuickSavePublisher.publish(Data([1]), to: directory, pattern: "plain",
                                                                 at: stamp, timeZone: utc)) { error in
                XCTAssertEqual(error as? QuickSavePublisher.Failure, .unsafeDirectory)
            }
            XCTAssertTrue(try names(in: directory).isEmpty)

            try chmodACL(["-N"], for: directory)
            try chmodACL(["+a", "everyone deny delete"], for: directory)
            let url = try QuickSavePublisher.publish(Data([1]), to: directory, pattern: "plain",
                                                     at: stamp, timeZone: utc)
            XCTAssertEqual(try Data(contentsOf: url), Data([1]))
            XCTAssertEqual(try names(in: directory), ["plain.png"])
        }
    }

    private func chmodACL(_ arguments: [String], for directory: URL) throws {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/bin/chmod")
        process.arguments = arguments + [directory.path]
        try process.run()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            throw NSError(domain: NSPOSIXErrorDomain, code: Int(process.terminationStatus))
        }
    }
    #endif

    func testExhaustedCandidateNamesPreserveFilesAndRemoveTemporaryEntries() throws {
        try inTemporaryDirectory { directory in
            let existingBytes = Data([0x13])
            for sequence in 1...QuickSaveName.maximumSequence {
                let name = try QuickSaveName.render("plain", at: stamp, timeZone: utc, sequence: sequence)
                try existingBytes.write(to: directory.appendingPathComponent(name))
            }
            XCTAssertThrowsError(try QuickSavePublisher.publish(Data([1]), to: directory, pattern: "plain",
                                                                at: stamp, timeZone: utc)) { error in
                XCTAssertEqual(error as? QuickSavePublisher.Failure, .namesExhausted)
            }
            let names = try names(in: directory)
            XCTAssertEqual(names.count, QuickSaveName.maximumSequence)
            for name in names {
                XCTAssertEqual(try Data(contentsOf: directory.appendingPathComponent(name)), existingBytes)
            }
        }
    }

    private func inTemporaryDirectory(_ body: (URL) throws -> Void) throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: directory) }
        try body(directory)
    }

    private func names(in directory: URL) throws -> [String] {
        try FileManager.default.contentsOfDirectory(atPath: directory.path)
    }
}

private final class Results: @unchecked Sendable {
    private let lock = NSLock()
    private var values: [Int: Result<URL, Error>] = [:]

    func record(_ index: Int, result: Result<URL, Error>) {
        lock.lock()
        defer { lock.unlock() }
        values[index] = result
    }

    func snapshot() -> [Int: Result<URL, Error>] {
        lock.lock()
        defer { lock.unlock() }
        return values
    }
}
