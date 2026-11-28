// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "Notifier",
    platforms: [.macOS(.v14)],
    products: [
        .executable(name: "notifier-hook", targets: ["notifier-hook"]),
        .executable(name: "NotifierApp", targets: ["NotifierApp"]),
    ],
    targets: [
        .target(name: "NotifierCore"),
        .executableTarget(name: "notifier-hook", dependencies: ["NotifierCore"]),
        .executableTarget(name: "NotifierApp", dependencies: ["NotifierCore"]),
        .testTarget(
            name: "NotifierCoreTests",
            dependencies: ["NotifierCore"],
            resources: [.copy("Fixtures")]
        ),
    ]
)
