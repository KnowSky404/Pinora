import XCTest
@testable import PinoraCaptureCore

final class AnnotationOutputPolicyTests: XCTestCase {
    func testNormalAndMaskedPermissionsEnumerateEveryAction() {
        typealias Policy = AnnotationOutputPolicy
        XCTAssertEqual(Policy.Action.allCases.filter { Policy.allows($0, for: .normal) },
                       [.savePNG, .saveJPEG, .copyPNG, .quickSavePNG, .pin, .recognizeText, .scanQR])
        XCTAssertEqual(Policy.Action.allCases.filter { Policy.allows($0, for: .maskedPNG) },
                       [.savePNG])
    }

    func testUnavailableAndStaleCannotAuthorizeAnyAction() {
        typealias Policy = AnnotationOutputPolicy
        for action in Policy.Action.allCases {
            XCTAssertFalse(Policy.allows(action, for: .unavailable))
            XCTAssertFalse(Policy.allows(action, for: .stale))
        }
    }
}
