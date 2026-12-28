import Foundation

struct TerminalSize: Equatable, Sendable {
    var columns: Int
    var rows: Int
}

/// Why a terminal that had opened ended.
enum TerminalEnd: Equatable, Sendable {
    /// The shell exited. The value is what a shell would show, or nil if the other side did not say.
    case exited(Int32?)
    /// The connection broke. The user did not ask for it.
    case lost(Bilingual)
}

/// What a terminal view is connected to: a local shell, an SSH shell or a Telnet connection.
/// The handlers given to its initializer run on the main queue, and never after `close()`.
protocol TerminalBackend: AnyObject, Sendable {
    /// Keeps the order of the calls. Returns at once.
    func write(_ data: [UInt8])
    func resize(to size: TerminalSize)
    /// Ends everything the terminal holds. Returns when it is gone, within a few seconds.
    func close() async
}
