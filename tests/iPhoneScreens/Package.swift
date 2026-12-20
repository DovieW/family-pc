// swift-tools-version: 5.9
import PackageDescription

// The hostless XCTest bundle renders SwiftUI views from the client. No app
// product, signing identity, simulator installation or external packages.
let package = Package(
    name: "Interfaces",
    platforms: [.iOS(.v17)],
    products: [.library(name: "Interfaces", targets: ["Interfaces"])],
    targets: [
        .target(name: "Interfaces"),
        .testTarget(name: "InterfacesTests", dependencies: ["Interfaces"])
    ]
)
