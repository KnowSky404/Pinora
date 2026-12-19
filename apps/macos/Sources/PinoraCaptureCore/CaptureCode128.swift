import CoreGraphics
import Vision

/// Offline recognition of one explicitly enabled linear symbology.
package enum CaptureCode128 {
    package struct Unsupported: Error {}

    package static func scan(_ image: CGImage) throws -> CaptureOCRResult {
        try Task.checkCancellation()
        let request = VNDetectBarcodesRequest()
        guard try request.supportedSymbologies().contains(.code128) else { throw Unsupported() }
        request.symbologies = [.code128]
        let handler = VNImageRequestHandler(cgImage: image, orientation: .up, options: [:])
        try handler.perform([request])
        try Task.checkCancellation()
        let payloads = (request.results ?? []).prefix(128).compactMap {
            $0.symbology == .code128 ? $0.payloadStringValue : nil
        }
        return CaptureOCRResult.assembleQR(payloads)
    }
}
