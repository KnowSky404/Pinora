import Foundation

public enum SelectionAspect: Int, CaseIterable {
    case square, standard, wide

    public var title: String {
        switch self {
        case .square: "1:1"
        case .standard: "4:3"
        case .wide: "16:9"
        }
    }

    public func inscribedCrop(in crop: CGRect) -> CGRect? {
        let ratio: (CGFloat, CGFloat) = switch self {
        case .square: (1, 1)
        case .standard: (4, 3)
        case .wide: (16, 9)
        }
        guard !crop.isEmpty, crop == crop.integral,
              [crop.minX, crop.minY, crop.width, crop.height].allSatisfy(\.isFinite) else { return nil }
        let units = floor(min(crop.width / ratio.0, crop.height / ratio.1))
        guard units >= 1 else { return nil }
        let width = units * ratio.0
        let height = units * ratio.1
        let target = CGRect(x: crop.minX + floor((crop.width - width) / 2),
                            y: crop.minY + floor((crop.height - height) / 2),
                            width: width, height: height)
        return crop.contains(target) ? target : nil
    }
}
