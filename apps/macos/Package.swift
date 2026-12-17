// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "PinoraMac",
    platforms: [.macOS(.v14)],
    products: [.executable(name: "Pinora", targets: ["Pinora"])],
    targets: [
        .target(name: "PinoraCaptureCore"),
        .executableTarget(name: "Pinora", dependencies: ["PinoraCaptureCore"]),
        .testTarget(name: "PinoraCaptureCoreTests", dependencies: ["PinoraCaptureCore"])
    ]
)
