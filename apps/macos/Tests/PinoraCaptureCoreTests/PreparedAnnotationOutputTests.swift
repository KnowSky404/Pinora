import Foundation
import XCTest
@testable import PinoraCaptureCore

final class PreparedAnnotationOutputTests: XCTestCase {
    @MainActor
    func testOnlyEncodedAppliedSnapshotIsDelivered() async {
        let result = await PreparedAnnotationOutput.prepare(applied: [UInt8(1), 2], isCurrent: { true }) {
            XCTAssertEqual($0, [1, 2])
            return Data([3, 4])
        }
        guard case let .ready(output) = result else { return XCTFail("Missing output") }
        XCTAssertEqual(output.png, Data([3, 4]))
    }

    @MainActor
    func testCancellationFailureAndStalenessProduceNoOutput() async {
        let absent = await PreparedAnnotationOutput.prepare(applied: nil as Int?, isCurrent: { true }) { _ in
            XCTFail("Should not encode a cancelled edit"); return nil
        }
        guard case .unavailable = absent else { return XCTFail("Expected unavailable") }

        let failed = await PreparedAnnotationOutput.prepare(applied: 1, isCurrent: { true }) { _ in nil }
        guard case .encodingFailed = failed else { return XCTFail("Expected encoding failure") }

        let initiallyStale = await PreparedAnnotationOutput.prepare(applied: 1, isCurrent: { false }) { _ in
            XCTFail("Should not encode an already stale edit"); return nil
        }
        guard case .unavailable = initiallyStale else { return XCTFail("Expected unavailable") }

        var current = true
        let stale = await PreparedAnnotationOutput.prepare(applied: 1, isCurrent: { current }) { _ in
            await Task.yield()
            current = false
            return Data([4])
        }
        guard case .unavailable = stale else { return XCTFail("An expired edit cannot be delivered") }
    }
}
