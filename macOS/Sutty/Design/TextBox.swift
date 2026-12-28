import AppKit
import SwiftUI

/// A text box of several lines that grows with its text. Keys reach the actions only after an
/// input method has finished with them, so the last Korean syllable is never lost.
struct TextBox: NSViewRepresentable {
    @Binding var text: String
    var label: String
    var fontSize: CGFloat = 12.5
    var isMonospaced = false
    var maximumHeight: CGFloat = 130
    var isEnabled = true
    /// Each new value takes the keyboard to the box, with the cursor at the end.
    var focusRequest = 0
    /// Shift and Return start a new line. Option and Return always do.
    var breaksOnShift = true
    /// In UTF-16 units. Text that would make it longer is not taken.
    var maximumLength = Int.max
    var onFocus: () -> Void = {}
    var onBlur: () -> Void = {}
    /// These return true when they used the key.
    var onReturn: (_ line: String) -> Bool = { _ in false }
    var onAccept: (_ isTab: Bool) -> Bool = { _ in false }
    @Environment(\.palette) private var palette

    final class Scroll: NSScrollView {
        let box = Box()
        var maximumHeight: CGFloat = 130

        final class Box: NSTextView {
            var onFocus: () -> Void = {}
            override func becomeFirstResponder() -> Bool {
                let took = super.becomeFirstResponder()
                if took { onFocus() }
                return took
            }
            var onBlur: () -> Void = {}
            override func resignFirstResponder() -> Bool {
                let left = super.resignFirstResponder()
                if left { onBlur() }
                return left
            }
        }

        var fittingHeight: CGFloat {
            guard let container = box.textContainer, let manager = box.layoutManager else { return 18 }
            manager.ensureLayout(for: container)
            return min(maximumHeight, max(manager.usedRect(for: container).height, ceil(manager.defaultLineHeight(for: box.font ?? .systemFont(ofSize: 12)))))
        }
    }

    @MainActor
    final class Coordinator: NSObject, NSTextViewDelegate {
        var parent: TextBox
        var focusRequest: Int
        init(_ parent: TextBox) { (self.parent, focusRequest) = (parent, parent.focusRequest) }

        func textDidChange(_ notification: Notification) {
            guard let view = notification.object as? NSTextView else { return }
            parent.text = view.string
        }

        func textView(_ view: NSTextView, shouldChangeTextIn range: NSRange, replacementString text: String?) -> Bool {
            guard let text else { return true }
            let length = (view.string as NSString).length - range.length + (text as NSString).length
            return length <= parent.maximumLength || (text as NSString).length <= range.length
        }

        func textView(_ view: NSTextView, doCommandBy selector: Selector) -> Bool {
            let cursor = view.selectedRange()
            switch selector {
            case #selector(NSResponder.insertNewline(_:)):
                let event = NSApp.currentEvent
                if parent.breaksOnShift, event?.modifierFlags.contains(.shift) == true { return false }
                // A key that is held down must not send twice.
                if event?.type == .keyDown, event?.isARepeat == true { return true }
                let before = (view.string as NSString).substring(to: cursor.location)
                return parent.onReturn(before.components(separatedBy: "\n").last ?? "")
            case #selector(NSResponder.insertTab(_:)):
                if parent.onAccept(true) { return true }
                view.window?.selectNextKeyView(nil)
                return true
            case #selector(NSResponder.insertBacktab(_:)):
                view.window?.selectPreviousKeyView(nil)
                return true
            case #selector(NSResponder.moveRight(_:)):
                return cursor.length == 0 && cursor.location == (view.string as NSString).length && parent.onAccept(false)
            default: return false
            }
        }
    }

    func makeCoordinator() -> Coordinator { Coordinator(self) }

    func makeNSView(context: Context) -> Scroll {
        let scroll = Scroll()
        let box = scroll.box
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.documentView = box
        box.drawsBackground = false
        box.isRichText = false
        box.allowsUndo = true
        box.isVerticallyResizable = true
        box.autoresizingMask = [.width]
        box.textContainerInset = .zero
        box.textContainer?.lineFragmentPadding = 0
        box.textContainer?.widthTracksTextView = true
        // Commands and code are typed here: nothing may be "corrected".
        box.isAutomaticQuoteSubstitutionEnabled = false
        box.isAutomaticDashSubstitutionEnabled = false
        box.isAutomaticTextReplacementEnabled = false
        box.isAutomaticSpellingCorrectionEnabled = false
        box.delegate = context.coordinator
        return scroll
    }

    func updateNSView(_ scroll: Scroll, context: Context) {
        let coordinator = context.coordinator
        coordinator.parent = self
        let box = scroll.box
        scroll.maximumHeight = maximumHeight
        box.font = isMonospaced ? .monospacedSystemFont(ofSize: fontSize, weight: .regular) : .systemFont(ofSize: fontSize)
        box.textColor = NSColor(palette[isEnabled ? .textPrimary : .textFaint])
        box.insertionPointColor = NSColor(palette[.accentBlue])
        box.isEditable = isEnabled
        box.onFocus = onFocus
        box.onBlur = onBlur
        box.setAccessibilityLabel(label)
        // Text that is being composed must not be replaced under the input method.
        if box.string != text, !box.hasMarkedText() {
            box.string = text
            box.setSelectedRange(NSRange(location: (text as NSString).length, length: 0))
        }
        if coordinator.focusRequest != focusRequest {
            coordinator.focusRequest = focusRequest
            Task { @MainActor in
                guard let window = box.window else { return }
                window.makeFirstResponder(box)
                box.setSelectedRange(NSRange(location: (box.string as NSString).length, length: 0))
            }
        }
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView: Scroll, context: Context) -> CGSize? {
        guard let width = proposal.width, width.isFinite, width > 0 else { return nil }
        nsView.box.setFrameSize(NSSize(width: width, height: nsView.box.frame.height))
        return CGSize(width: width, height: nsView.fittingHeight)
    }
}
