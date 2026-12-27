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
        var key: HostKey
        var added: Date
        var lastUsed: Date?
        var id: Endpoint { endpoint }
    }

    /// One change to the list, kept so that a replaced key can be explained later.
    struct Activity: Codable, Equatable, Identifiable {
        enum Kind: String, Codable { case trusted, rotated, removed }
        var id = UUID()
        let date: Date
        let kind: Kind
        let endpoint: Endpoint
        var previous: String?
        var current: String?
        var reason = ""
    }

    fileprivate struct File: Codable {
        var version = 1
        var hosts: [Entry] = []
        var activity: [Activity]?
    }

    static let shared = KnownHosts(file: AppFolder.file("known-hosts.json"))
    static let changed = Notification.Name("sutty.knownhosts.changed")

    let file: URL
    private let lock = NSLock()

    init(file: URL) { self.file = file }

    func entries() throws -> [Entry] { try lock.withLock { try read().hosts } }
    func activity() throws -> [Activity] { try lock.withLock { try read().activity ?? [] }.reversed() }

    func key(for endpoint: Endpoint) throws -> HostKey? {
        try entries().first { $0.endpoint == endpoint }?.key
    }

    /// Saves the key of a new server. A key that is already saved is never replaced here.
    func trust(_ key: HostKey, for endpoint: Endpoint) throws {
        try change { content in
            if let saved = content.hosts.first(where: { $0.endpoint == endpoint }) {
                guard saved.key == key else { throw CocoaError(.fileWriteFileExists) }
                return false
            }
            content.hosts.append(Entry(endpoint: endpoint, key: key, added: .now, lastUsed: .now))
            content.record(.trusted, endpoint, previous: nil, current: key, reason: "Initial explicit trust")
            return true
        }
    }

    /// Replaces the key the user compared. If the saved key is another one by now, nothing changes.
    func rotate(_ endpoint: Endpoint, from old: HostKey, to new: HostKey, reason: String) throws {
        guard let reason = Self.reason(reason) else { throw InvalidValue("The host-key rotation reason is invalid.") }
        try change { content in
            guard let index = content.hosts.firstIndex(where: { $0.endpoint == endpoint }), content.hosts[index].key == old else {
                throw InvalidValue("The saved host key changed in the meantime. Check it again.")
            }
            content.hosts[index] = Entry(endpoint: endpoint, key: new, added: .now, lastUsed: .now)
            content.record(.rotated, endpoint, previous: old, current: new, reason: reason)
            return true
        }
    }

    func markUsed(_ endpoint: Endpoint) throws {
        try change(announces: false) { content in
            guard let index = content.hosts.firstIndex(where: { $0.endpoint == endpoint }) else { return false }
            content.hosts[index].lastUsed = .now
            return true
        }
    }

    struct KeyChanged: Error {}

    /// False if there was nothing to remove. With an expected key, a key that has changed since stays.
    @discardableResult
    func remove(_ endpoint: Endpoint, expecting key: HostKey? = nil, reason: String = "User removed trust") throws -> Bool {
        var isRemoved = false
        try change { content in
            guard let index = content.hosts.firstIndex(where: { $0.endpoint == endpoint }) else { return false }
            guard key == nil || content.hosts[index].key == key else { throw KeyChanged() }
            content.record(.removed, endpoint, previous: content.hosts.remove(at: index).key, current: nil, reason: reason)
            isRemoved = true
            return true
        }
        return isRemoved
    }

    /// The text in one line, or nil if it is empty, too long or has hidden characters.
    static func reason(_ text: String) -> String? {
        let text = text.precomposedStringWithCompatibilityMapping
        let hidden: Set<Unicode.GeneralCategory> = [.control, .format, .lineSeparator, .paragraphSeparator]
        guard !text.unicodeScalars.contains(where: { hidden.contains($0.properties.generalCategory) }) else { return nil }
        let line = text.split(whereSeparator: \.isWhitespace).joined(separator: " ")
        return line.isEmpty || line.count > 256 ? nil : line
    }

    private func change(announces: Bool = true, _ body: (inout File) throws -> Bool) throws {
        let isChanged = try lock.withLock {
            var content = try read()
            guard try body(&content) else { return false }
            let encoder = JSONEncoder()
            encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
            try AppFolder.write(encoder.encode(content), to: file)
            return true
        }
        if isChanged, announces { DispatchQueue.main.async { NotificationCenter.default.post(name: Self.changed, object: self) } }
    }

    private func read() throws -> File {
        guard FileManager.default.fileExists(atPath: file.path) else { return File() }
        let content = try JSONDecoder().decode(File.self, from: Data(contentsOf: file))
        guard content.version == 1 else { throw CocoaError(.fileReadUnknown) }
        return content
    }
}

private extension KnownHosts.File {
    mutating func record(_ kind: KnownHosts.Activity.Kind, _ endpoint: Endpoint, previous: HostKey?, current: HostKey?, reason: String = "") {
        func text(_ key: HostKey?) -> String? { key.map { "\($0.type) \($0.fingerprint)" } }
        let new = KnownHosts.Activity(date: .now, kind: kind, endpoint: endpoint, previous: text(previous), current: text(current), reason: reason)
        activity = Array(((activity ?? []) + [new]).suffix(500))
    }
}
