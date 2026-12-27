import Foundation

/// The steps of the last connections, without a name, an address or any text. A support bundle is
/// made from these and nothing else.
final class ConnectionEvents: @unchecked Sendable {
    struct Event: Equatable, Sendable {
        let sequence: Int
        let date: Date
        let correlation: String
        let stage: ConnectionStage
        let status: StageStatus
        /// Since the step began.
        let milliseconds: Int?
    }

    static let shared = ConnectionEvents()

    private let limit: Int
    private let lock = NSLock()
    private var stored: [Event] = []
    private var sequence = 0

    init(limit: Int = 256) { self.limit = limit }

    func append(_ correlation: String, _ stage: ConnectionStage, _ status: StageStatus, at date: Date = .now) {
        lock.withLock {
            let began = stored.last { $0.correlation == correlation && $0.stage == stage }.flatMap { $0.status == .running ? $0.date : nil }
            sequence += 1
            stored.append(Event(sequence: sequence, date: date, correlation: correlation, stage: stage, status: status,
                                milliseconds: began.map { min(86_400_000, max(0, Int(date.timeIntervalSince($0) * 1000))) }))
            while stored.count > limit { removeOldest() }
        }
    }

    /// The oldest event that a later one of the same step replaced. The last state of a step goes only when nothing else is left.
    private func removeOldest() {
        var latest = Set<String>()
        var oldest: Int?
        for index in stored.indices.reversed() where !latest.insert("\(stored[index].correlation) \(stored[index].stage)").inserted { oldest = index }
        stored.remove(at: oldest ?? 0)
    }

    func events(_ correlation: String) -> [Event] { lock.withLock { stored.filter { $0.correlation == correlation } } }
}
