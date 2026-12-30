import Foundation

/// A single server for both discovery and chat. Credentials never belong in its URL.
struct VLLMServer: Equatable {
    static let standard = VLLMServer("http://127.0.0.1:8000")!
    let address: String
    let authority: String
    let isLoopback: Bool

    init?(_ input: String) {
        let text = input.trimmed
        let raw = text.contains("://") ? text : "http://" + text
        guard !text.isEmpty, raw.utf16.count <= 2048, !raw.hasControlCharacters, !raw.contains("\\"),
              var url = URLComponents(string: raw), let scheme = url.scheme?.lowercased(), ["http", "https"].contains(scheme),
              let host = url.host?.lowercased(), !host.isEmpty, url.user == nil, url.password == nil,
              url.query == nil, url.fragment == nil, (1...65535).contains(url.port ?? 80) else { return nil }
        url.scheme = scheme
        url.host = host
        var path = url.percentEncodedPath
        while path.hasSuffix("/") { path.removeLast() }
        if path.hasSuffix("/v1") { path.removeLast(3) }
        while path.hasSuffix("/") { path.removeLast() }
        url.percentEncodedPath = path
        guard let base = url.url, base.host != nil else { return nil }
        address = base.absoluteString
        authority = host + (url.port.map { ":\($0)" } ?? "")
        let octets = host.split(separator: ".", omittingEmptySubsequences: false)
        isLoopback = host == "localhost" || host == "[::1]" || host == "::1" ||
            (octets.count == 4 && octets.first == "127" && octets.allSatisfy { part in
                guard let number = UInt8(part) else { return false }
                return String(number) == part
            })
    }

    func endpoint(_ path: String, localOnly: Bool = AIProvider.isLocalOnly) throws -> String {
        guard !localOnly || isLoopback else { throw AIFailure.consent }
        return address + "/v1/" + path
    }
}
