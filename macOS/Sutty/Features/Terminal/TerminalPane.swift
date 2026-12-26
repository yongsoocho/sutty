import SwiftUI

/// Places a session's own AppKit view. The view moves between tabs and panes with its session,
/// while SwiftUI makes and drops the holder around it as it likes. A holder that is dropped
/// late therefore cannot take the view away from its new place.
struct TerminalPane: NSViewRepresentable {
    let view: TerminalSurface

    func makeNSView(context: Context) -> NSView {
        let holder = NSView()
        place(in: holder)
        return holder
    }

    func updateNSView(_ holder: NSView, context: Context) {
        if view.superview !== holder { place(in: holder) }
    }

    private func place(in holder: NSView) {
        holder.subviews.forEach { $0.removeFromSuperview() }
        view.frame = holder.bounds
        view.autoresizingMask = [.width, .height]
        holder.addSubview(view)
    }
}
