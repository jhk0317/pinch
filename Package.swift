// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "Notifier",
    platforms: [.macOS(.v14)],
    products: [
        .executable(name: "notifier-hook", targets: ["notifier-hook"]),
        .executable(name: "NotifierApp", targets: ["NotifierApp"]),
    ],
    dependencies: [
        // Updates (spec §5.10). Pinned: a new Sparkle is a reviewed change, not a silent one.
        .package(url: "https://github.com/sparkle-project/Sparkle", exact: "2.10.1"),
    ],
    targets: [
        .target(name: "NotifierCore"),
        .executableTarget(name: "notifier-hook", dependencies: ["NotifierCore"]),
        .executableTarget(
            name: "NotifierApp",
            dependencies: ["NotifierCore", .product(name: "Sparkle", package: "Sparkle")]
        ),
        .testTarget(
            name: "NotifierCoreTests",
            dependencies: ["NotifierCore"],
            resources: [.copy("Fixtures")]
        ),
    ]
)
