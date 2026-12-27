import Darwin
import Foundation

/// A server address in one normal form, so that one server has one identity.
struct Endpoint: Hashable, Codable, Sendable, CustomStringConvertible {
    let host: String
    let port: Int

    /// Nil for anything that is not a plain DNS name or IP address.
    init?(host: String, port: Int) {
        guard (1...65535).contains(port) else { return nil }
        var name = host.trimmingCharacters(in: .whitespaces)
        if name.hasPrefix("["), name.hasSuffix("]"), name.contains(":") { name = String(name.dropFirst().dropLast()) }
        if let address = Self.normalizedAddress(name) {
            self.host = address
        } else {
            // A numeric form such as 127.1 would reach an address the user did not see.
            guard !name.contains(":"), name.contains(where: { !$0.isNumber && $0 != "." }) else { return nil }
            var components = URLComponents()
            components.host = name // Also turns an international name into its ASCII form.
            guard let encoded = components.encodedHost?.lowercased() else { return nil }
            let ascii = encoded.hasSuffix(".") ? String(encoded.dropLast()) : encoded
            guard (1...253).contains(ascii.count), !ascii.hasPrefix("-"),
                  ascii.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber || "-._".contains($0)) }) else { return nil }
            self.host = ascii
        }
        self.port = port
    }

    var description: String { "\(host.contains(":") ? "[\(host)]" : host):\(port)" }

    private static func normalizedAddress(_ text: String) -> String? {
        var four = in_addr()
        var six = in6_addr()
        var buffer = [CChar](repeating: 0, count: Int(INET6_ADDRSTRLEN))
        if inet_pton(AF_INET, text, &four) == 1 {
            // 010 is ten here and eight in other programs, so it is no address.
            return inet_ntop(AF_INET, &four, &buffer, socklen_t(buffer.count)).map { String(cString: $0) }.flatMap { $0 == text ? $0 : nil }
        }
        if inet_pton(AF_INET6, text, &six) == 1 {
            return inet_ntop(AF_INET6, &six, &buffer, socklen_t(buffer.count)).map { String(cString: $0) }
        }
        return nil
    }
}

/// An address from a link, such as ssh://user@server:2222. It only fills in the connection
/// form. A link never connects by itself and never carries a password.
struct ConnectionLink: Equatable {
    enum Kind: String { case ssh, telnet }
    let kind: Kind
    let user: String
    let endpoint: Endpoint

    init?(_ url: URL) {
        guard let scheme = url.scheme?.lowercased(), let kind = Kind(rawValue: scheme),
              let parts = URLComponents(url: url, resolvingAgainstBaseURL: false),
              parts.password == nil, parts.query == nil, parts.fragment == nil,
              parts.path.isEmpty || parts.path == "/",
              let host = parts.host,
              let endpoint = Endpoint(host: host, port: parts.port ?? (kind == .ssh ? 22 : 23)) else { return nil }
        let user = parts.user ?? ""
        guard ConnectionLink.isValid(user: user) else { return nil }
        self.kind = kind
        self.user = user
        self.endpoint = endpoint
    }

    static func isValid(user: String) -> Bool {
        user.utf8.count <= 256 && !user.hasPrefix("-")
            && !user.unicodeScalars.contains { $0.properties.generalCategory == .control || $0 == " " }
    }
}
