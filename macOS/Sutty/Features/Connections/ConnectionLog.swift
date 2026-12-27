import Foundation

/// What happened while connecting, newest last. It is kept in memory only and never holds a secret.
final class ConnectionLog: @unchecked Sendable {
    enum Severity: Int, CaseIterable, Comparable, Sendable {
        case verbose, debug, information, warning, error, critical
        static func < (a: Self, b: Self) -> Bool { a.rawValue < b.rawValue }

        var title: String { ["VERBOSE", "DEBUG", "INFO", "WARN", "ERROR", "CRITICAL"][rawValue] }
    }

    struct Entry: Identifiable, Sendable {
        let id: Int
        let date: Date
        let session: UUID
        let title: String
        let endpoint: String
        let severity: Severity
        let category: String
        let message: Bilingual
        let detail: String?
    }

    static let shared = ConnectionLog()
    static let changed = Notification.Name("sutty.log.changed")
    private static let limit = 5000

    private let lock = NSLock()
    private var stored: [Entry] = []
    private var number = 0
    private var hasNews = false

    var entries: [Entry] { lock.withLock { stored } }

    func append(_ entry: (Int) -> Entry) {
        let isFirst = lock.withLock {
            number += 1
            stored.append(entry(number))
            if stored.count > Self.limit { stored.removeFirst(stored.count - Self.limit) }
            defer { hasNews = true }
            return !hasNews
        }
        announce(isFirst)
    }

    func clear() {
        lock.withLock { stored = [] }
        announce(true)
    }

    /// A burst of lines becomes one notification.
    private func announce(_ isFirst: Bool) {
        guard isFirst else { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) { [self] in
            lock.withLock { hasNews = false }
            NotificationCenter.default.post(name: Self.changed, object: self)
        }
    }

    /// Text from a server or a library, without control characters and without anything that looks like a secret.
    static func clean(_ text: String, limit: Int = 16_384) -> String {
        var result = String(String.UnicodeScalarView(text.unicodeScalars.map {
            $0.properties.generalCategory == .control && $0 != "\n" && $0 != "\t" ? " " : $0
        }))
        for pattern in ["(?i)(password|passphrase|passwd|secret|token|api[_-]?key)(\\s*[=:]\\s*)\\S+", "(?i)(bearer)(\\s+)\\S+"] {
            result = result.replacingOccurrences(of: pattern, with: "$1$2[REDACTED]", options: .regularExpression)
        }
        result = result.replacingOccurrences(of: "(?s)-----BEGIN [^-]*PRIVATE KEY-----.*?(-----END [^-]*PRIVATE KEY-----|$)", with: "[REDACTED PRIVATE KEY]",
                                             options: .regularExpression)
        return String(result.prefix(limit))
    }
}

/// Writes log lines for one session.
struct SessionLog: Sendable {
    let session: UUID
    let title: String
    let endpoint: String

    func callAsFunction(_ severity: ConnectionLog.Severity, _ category: String, _ korean: String, _ english: String, _ detail: String? = nil) {
        ConnectionLog.shared.append { number in
            ConnectionLog.Entry(id: number, date: .now, session: session, title: ConnectionLog.clean(title, limit: 256), endpoint: endpoint,
                                severity: severity, category: category,
                                message: Bilingual(ConnectionLog.clean(korean), ConnectionLog.clean(english)),
                                detail: detail.map { ConnectionLog.clean($0, limit: 65_536) })
        }
    }

    func callAsFunction(_ category: String, _ failure: ConnectionFailure) {
        self(failure.isCancelled ? .information : .error, category, "\(failure.reason.korean) \(failure.advice.korean)",
             "\(failure.reason.english) \(failure.advice.english)", "stage=\(failure.stage.rawValue); code=\(failure.code)")
    }
}
