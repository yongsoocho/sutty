// swift-tools-version:5.10
import PackageDescription

// A check of the SSH library before the app uses it. Scripts/ssh-probe.sh builds and runs it.
let package = Package(
    name: "SSHProbe",
    platforms: [.macOS(.v14)],
    targets: [
        .systemLibrary(name: "CLibssh2"),
        .executableTarget(name: "SSHProbe", dependencies: ["CLibssh2"], linkerSettings: [.linkedLibrary("crypto")]),
    ]
)
