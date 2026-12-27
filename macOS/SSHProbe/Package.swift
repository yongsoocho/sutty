// swift-tools-version:5.10
import PackageDescription

// A check of the SSH library before the app uses it. Scripts/ssh-probe.sh builds and runs it.
let package = Package(
    name: "SSHProbe",
    platforms: [.macOS(.v14)],
    targets: [
        // The script also passes the folder of the CLibssh2 module, which the app uses as well.
        .executableTarget(name: "SSHProbe", linkerSettings: [.linkedLibrary("ssh2"), .linkedLibrary("crypto")]),
    ]
)
