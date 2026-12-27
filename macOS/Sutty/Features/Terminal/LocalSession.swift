import AppKit
import SwiftTerm

/// A local shell and the one view that shows it.
@MainActor
final class LocalSession: ObservableObject {
    enum State: Equatable {
        case starting
        case running
        case ended
        case failed(String)
    }

    @Published private(set) var state = State.starting
    @Published private(set) var title = ""
    @Published private(set) var size = LocalShell.Size(columns: 80, rows: 25)

    let view = TerminalSurface()
    private let configuration: ShellConfiguration
    private var shell: LocalShell?
    private var restarting: Task<Void, Never>?
    private var isClosed = false

    var shellName: String { configuration.name }
    var isRunning: Bool { state == .running || state == .starting }

    init(configuration: ShellConfiguration = .current()) {
        self.configuration = configuration
        view.terminalDelegate = self
        size = currentSize
    }

    private var currentSize: LocalShell.Size {
        let terminal = view.getTerminal()
        return .init(columns: terminal.cols, rows: terminal.rows)
    }

    func start() {
        guard shell == nil, restarting == nil, !isClosed else { return }
        open()
    }

    /// A second request during a restart joins it, so no shell is replaced without being closed.
    func restart() {
        guard restarting == nil, !isClosed else { return }
        restarting = Task {
            await shell?.close()
            shell = nil
            restarting = nil
            guard !isClosed else { return }
            view.feed(text: "\u{1B}c") // Full reset: modes a program left on must not remain.
            title = ""
            open()
        }
    }

    func close() async {
        isClosed = true
        await restarting?.value
        await shell?.close()
        shell = nil
    }

    func copyScreen() {
        let text = view.visibleText
        // A blank screen leaves the clipboard alone.
        guard !text.isEmpty else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }

    private func open() {
        state = .starting
        size = currentSize
        do {
            shell = try LocalShell(configuration, size: size) { [weak view] in
                view?.feed(byteArray: $0)
            } onEnd: { [weak self] _ in
                self?.state = .ended
            }
            state = .running
        } catch {
            state = .failed(error.localizedDescription)
        }
    }
}

extension LocalSession: @preconcurrency TerminalViewDelegate {
    func send(source: TerminalView, data: ArraySlice<UInt8>) { shell?.write(Array(data)) }

    func sizeChanged(source: TerminalView, newCols: Int, newRows: Int) {
        let changed = LocalShell.Size(columns: newCols, rows: newRows)
        shell?.resize(to: changed)
        // The view reports this while SwiftUI lays it out, when state must not change.
        DispatchQueue.main.async { [weak self] in self?.size = changed }
    }

    func setTerminalTitle(source: TerminalView, title: String) {
        self.title = String(title.filter { !$0.unicodeScalars.contains { $0.properties.generalCategory == .control } }.prefix(256))
    }

    func requestOpenLink(source: TerminalView, link: String, params: [String: String]) {
        // Text on screen comes from other machines. Only web pages open, and only on a Command click.
        guard let url = URL(string: link), ["http", "https"].contains(url.scheme?.lowercased()) else { return }
        NSWorkspace.shared.open(url)
    }

    // Programs can neither read nor replace the clipboard (OSC 52), as on Windows.
    func clipboardCopy(source: TerminalView, content: Data) {}
    func clipboardRead(source: TerminalView) -> Data? { nil }
    func hostCurrentDirectoryUpdate(source: TerminalView, directory: String?) {}
    func scrolled(source: TerminalView, position: Double) {}
    func bell(source: TerminalView) {}
    func iTermContent(source: TerminalView, content: ArraySlice<UInt8>) {}
    func rangeChanged(source: TerminalView, startY: Int, endY: Int) {}
}
