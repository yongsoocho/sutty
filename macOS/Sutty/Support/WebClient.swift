import Foundation

/// Small requests to a single destination. No redirects, no cookies, no cache, and answers of a limited size.
struct WebClient {
    struct Failure: LocalizedError {
        let status: Int
        let body: Data
        var errorDescription: String? { "HTTP \(status)" }
    }

    struct TooLarge: Error {}

    private final class NoRedirects: NSObject, URLSessionTaskDelegate {
        // A redirect must never replay a chat, an attachment or a key at another URL.
        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                        newRequest request: URLRequest, completionHandler: @escaping @Sendable (URLRequest?) -> Void) {
            completionHandler(nil)
        }
    }

    static func session(timeout: TimeInterval, isDirect: Bool = false, deadline: TimeInterval? = nil) -> URLSession {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = timeout
        configuration.timeoutIntervalForResource = deadline ?? max(timeout, 600)
        if isDirect { configuration.connectionProxyDictionary = [:] }
        configuration.httpShouldSetCookies = false
        configuration.httpCookieAcceptPolicy = .never
        configuration.urlCache = nil
        configuration.urlCredentialStorage = nil
        return URLSession(configuration: configuration, delegate: NoRedirects(), delegateQueue: nil)
    }

    var timeout: TimeInterval = 15
    var limit = 65536
    /// Goes past the proxy of the system, and ends after the timeout even if the answer is still coming.
    var isDirect = false

    func get(_ address: URL) async throws -> Data { try await send(URLRequest(url: address)) }

    func send(_ request: URLRequest) async throws -> Data {
        let session = Self.session(timeout: timeout, isDirect: isDirect, deadline: isDirect ? timeout : nil)
        defer { session.finishTasksAndInvalidate() }
        let (bytes, response) = try await session.bytes(for: request)
        var data = Data()
        if response.expectedContentLength > Int64(limit) { throw TooLarge() }
        for try await byte in bytes {
            data.append(byte)
            if data.count > limit { throw TooLarge() }
        }
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        guard (200..<300).contains(status) else { throw Failure(status: status, body: data) }
        return data
    }
}
