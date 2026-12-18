import Foundation

public enum SelectionSizePreset: Int, CaseIterable {
    case square, hd, fullHD

    public var title: String {
        switch self {
        case .square: "Square · 512 × 512 px"
        case .hd: "HD · 1280 × 720 px"
        case .fullHD: "Full HD · 1920 × 1080 px"
        }
    }

    private var size: CGSize {
        switch self {
        case .square: CGSize(width: 512, height: 512)
        case .hd: CGSize(width: 1280, height: 720)
        case .fullHD: CGSize(width: 1920, height: 1080)
        }
    }

    public func crop(centeredOn selection: CGRect, within image: CGSize) -> CGRect? {
        Self.crop(size: size, centeredOn: selection, within: image)
    }

    static func crop(size: CGSize, centeredOn selection: CGRect, within image: CGSize) -> CGRect? {
        guard [selection.minX, selection.minY, selection.maxX, selection.maxY, image.width, image.height]
            .allSatisfy({ $0.isFinite && $0.rounded(.down) == $0 }),
              image.width >= size.width, image.height >= size.height,
              selection.width > 0, selection.height > 0,
              CGRect(origin: .zero, size: image).contains(selection) else { return nil }
        let x = min(max(0, (selection.midX - size.width / 2).rounded(.down)), image.width - size.width)
        let y = min(max(0, (selection.midY - size.height / 2).rounded(.down)), image.height - size.height)
        return CGRect(origin: CGPoint(x: x, y: y), size: size)
    }
}
