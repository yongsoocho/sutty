import SwiftUI

/// Places a session's own AppKit view. The view belongs to the session, so SwiftUI can rebuild
/// the screen without losing the terminal's content.
struct TerminalPane: NSViewRepresentable {
    let view: TerminalSurface

    func makeNSView(context: Context) -> TerminalSurface {
        DispatchQueue.main.async { [weak view] in
            guard let view else { return }
            view.window?.makeFirstResponder(view)
        }
        return view
    }

    func updateNSView(_ view: TerminalSurface, context: Context) {}
}
