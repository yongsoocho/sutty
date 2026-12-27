import Foundation
import Security

/// The secrets the user chose to keep for one saved host.
struct CredentialSecret: Codable, Equatable {
    var password = ""
    var privateKeyPassphrase = ""
    var routePassword = ""
    var routePrivateKeyPassphrase = ""
    var isEmpty: Bool { [password, privateKeyPassphrase, routePassword, routePrivateKeyPassphrase].allSatisfy(\.isEmpty) }
}

struct VaultError: LocalizedError {
    let status: OSStatus
    var errorDescription: String? {
        SecCopyErrorMessageString(status, nil) as String? ?? "Keychain error \(status)"
    }
}

/// Saved secrets, one Keychain item each. Files hold only the item's random name.
struct CredentialVault {
    static let hosts = CredentialVault(service: "io.github.yongsoocho.sutty.host"
        + (AppFolder.isTestHost(ProcessInfo.processInfo.environment) ? ".test" : ""))

    /// A second copy of the app with its own data folder also has its own secrets.
    let service: String
    init(service: String) {
        self.service = ProcessInfo.processInfo.environment["SUTTY_DATA"] == nil ? service : service + ".test"
    }

    private func item(_ id: String?) -> [CFString: Any] {
        var item: [CFString: Any] = [kSecClass: kSecClassGenericPassword, kSecAttrService: service]
        if let id { item[kSecAttrAccount] = id }
        return item
    }

    @discardableResult
    func store(_ secret: CredentialSecret, id existing: String? = nil) throws -> String {
        guard !secret.isEmpty else { throw InvalidValue("At least one credential value is required.") }
        let id = existing ?? UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
        try store(data: JSONEncoder().encode(secret), id: id)
        return id
    }

    func read(_ id: String) throws -> CredentialSecret? {
        try data(id).map { try JSONDecoder().decode(CredentialSecret.self, from: $0) }
    }

    func store(text: String, id: String) throws { try store(data: Data(text.utf8), id: id) }
    func text(_ id: String) throws -> String? { try data(id).map { String(decoding: $0, as: UTF8.self) } }

    private func store(data: Data, id: String) throws {
        var status = SecItemUpdate(item(id) as CFDictionary, [kSecValueData: data] as CFDictionary)
        if status == errSecItemNotFound {
            var new = item(id)
            new[kSecValueData] = data
            new[kSecAttrAccessible] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
            new[kSecAttrLabel] = "Sutty"
            status = SecItemAdd(new as CFDictionary, nil)
        }
        guard status == errSecSuccess else { throw VaultError(status: status) }
    }

    private func data(_ id: String) throws -> Data? {
        var query = item(id)
        query[kSecReturnData] = true
        var result: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &result)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess else { throw VaultError(status: status) }
        return result as? Data
    }

    func delete(_ id: String) throws {
        let status = SecItemDelete(item(id) as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else { throw VaultError(status: status) }
    }

    /// Every item, for the count in Settings.
    func ids() throws -> [String] {
        var query = item(nil)
        query[kSecReturnAttributes] = true
        query[kSecMatchLimit] = kSecMatchLimitAll
        var result: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &result)
        if status == errSecItemNotFound { return [] }
        guard status == errSecSuccess else { throw VaultError(status: status) }
        return (result as? [[CFString: Any]] ?? []).compactMap { $0[kSecAttrAccount] as? String }
    }

    func deleteAll() throws { for id in try ids() { try delete(id) } }
}
