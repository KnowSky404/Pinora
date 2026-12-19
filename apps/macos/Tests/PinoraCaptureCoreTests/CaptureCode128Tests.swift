import CoreImage
import CoreImage.CIFilterBuiltins
import Foundation
import XCTest
@testable import PinoraCaptureCore

final class CaptureCode128Tests: XCTestCase {
    func testNativeVisionReturnsExactCode128Text() throws {
        let message = "PINORA128-2026"
        let filter = CIFilter.code128BarcodeGenerator()
        filter.message = Data(message.utf8)
        filter.quietSpace = 14
        filter.barcodeHeight = 70
        let code = try XCTUnwrap(filter.outputImage)
            .transformed(by: CGAffineTransform(scaleX: 3, y: 3))
        let image = try XCTUnwrap(CIContext(options: [.useSoftwareRenderer: true]).createCGImage(code, from: code.extent))
        XCTAssertEqual(try CaptureCode128.scan(image), .init(text: message, truncated: false))
    }
}
