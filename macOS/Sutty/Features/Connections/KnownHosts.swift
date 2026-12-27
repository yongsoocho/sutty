import CryptoKit
import Foundation

/// The public key a server shows. It is no secret.
struct HostKey: Equatable, Codable, Sendable {
    let data: Data

    /// The key's own type, the first text in it, such as ssh-ed25519.
    var type: String {
        guard data.count > 4 else { return "" }
        let length = data.prefix(4).reduce(0) { $0 << 8 | Int($1) }
        guard length <= 64, data.count >= 4 + length else { return "" }
        return String(decoding: data.dropFirst(4).prefix(length), as: UTF8.self)
    }

    /// As ssh-keygen prints it.
    var fingerprint: String {
        "SHA256:" + Data(SHA256.hash(data: data)).base64EncodedString().replacingOccurrences(of: "=", with: "")
    }
}

/// The host keys the user has decided to trust. A file that cannot be read is an error, never
/// an empty list: otherwise a changed key would look like a new server.
final class KnownHosts: @unchecked Sendable {
    struct Entry: Codable, Equatable, Identifiable {
        let endpoint: Endpoint
        let key: HostKey
        let added: Date
        var id: Endpoint { endpoint }
    }

    private struct File: Codable {
        var version = 1
        var hosts: [Entry] = []
    }

    static let shared = KnownHosts(file: URL.applicationSupportDirectory.appending(path: "Sutty/known-hosts.json"))

    private let file: URL
    private let lock = NSLock()

    init(file: URL) { self.file = file }

    func entries() throws -> [Entry] { try lock.withLock { try read().hosts } }

    func key(for endpoint: Endpoint) throws -> HostKey? {
        try entries().first { $0.endpoint == endpoint }?.key
    }

    /// Saves the key of a new server. A key that is already saved is never replaced here.
    func trust(_ key: HostKey, for endpoint: Endpoint) throws {
        try lock.withLock {
            var content = try read()
            if let saved = content.hosts.first(where: { $0.endpoint == endpoint }) {
                guard saved.key == key else { throw CocoaError(.fileWriteFileExists) }
                return
            }
            content.hosts.append(Entry(endpoint: endpoint, key: key, added: .now))
            try write(content)
        }
    }

    func remove(_ endpoint: Endpoint) throws {
        try lock.withLock {
            var content = try read()
            content.hosts.removeAll { $0.endpoint == endpoint }
            try write(content)
        }
    }

    private func read() throws -> File {
        guard FileManager.default.fileExists(atPath: file.path) else { return File() }
        let content = try JSONDecoder().decode(File.self, from: Data(contentsOf: file))
        guard content.version == 1 else { throw CocoaError(.fileReadUnknown) }
        return content
    }

    private func write(_ content: File) throws {
        try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try encoder.encode(content).write(to: file, options: .atomic)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
    }
}
