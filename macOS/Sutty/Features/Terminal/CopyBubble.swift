import AppKit
import QuartzCore
import SwiftUI

/// The short answer to a copy or to a paste that was refused: a bubble in the colors of the connect button, whose tail
/// points at what it is about. It takes no clicks and goes away by itself. Only one shows at a time.
@MainActor
final class CopyBubble {
    enum Side { case above, below }

    /// Where a bubble goes, in the coordinates of its window.
    struct Place: Equatable {
        var frame: NSRect
        /// The tip of the tail, from the left edge of the bubble.
        var tail: CGFloat
        /// The bubble is below what it points at.
        var pointsUp: Bool
    }

    static let tail = NSSize(width: 20, height: 8)
    /// The room a bubble leaves to the edges of the window.
    private static let edge: CGFloat = 4
    private static var current: CopyBubble?

    /// Four less than the text of the terminal, but never too small to read.
    static func fontSize(_ settings: AppSettings) -> CGFloat { CGFloat(max(6, settings.terminalFontSize.clamped(8, 32) - 4)) }

    /// Next to an edge the bubble moves aside while its tail keeps pointing at the anchor. Without room on the side that
    /// was asked for it takes the other one.
    static func place(_ size: NSSize, radius: CGFloat, at anchor: NSRect, _ side: Side, gap: CGFloat, in room: NSSize) -> Place {
        let below = anchor.minY - gap - size.height
        let above = anchor.maxY + gap
        let fitsBelow = below >= edge, fitsAbove = above + size.height <= room.height - edge
        let pointsUp = side == .below ? fitsBelow || !fitsAbove : !fitsAbove && fitsBelow
        let y = min(max(pointsUp ? below : above, edge), max(edge, room.height - size.height - edge))
        let x = min(max(anchor.midX - size.width / 2, edge), max(edge, room.width - size.width - edge))
        let reach = radius + tail.width / 2
        return Place(frame: NSRect(x: x, y: y, width: size.width, height: size.height),
                     tail: min(max(anchor.midX - x, reach), max(reach, size.width - reach)), pointsUp: pointsUp)
    }

    /// - Parameters:
    ///   - anchor: What the tail points at, in the coordinates of the window.
    ///   - gap: The room between the anchor and the tip of the tail.
    ///   - owner: The terminal that the message is about. The bubble goes with it.
    static func show(_ message: String, at anchor: NSRect, _ side: Side, gap: CGFloat, seconds: Double, in window: NSWindow, owner: NSView?) {
        current?.close()
        guard window.isVisible else { return }
        let settings = SettingsStore.shared.current
        let room = window.contentView?.frame.size ?? window.frame.size
        let face = BubbleFace(message, fontSize: fontSize(settings), palette: Palette.of(ThemeCatalog.application(settings.theme)), room: room.width)
        let spot = place(face.bubble, radius: face.radius, at: anchor, side, gap: gap, in: room)
        (face.tail, face.pointsUp) = (spot.tail, spot.pointsUp)
        current = CopyBubble(face, at: spot.frame.insetBy(dx: -BubbleFace.margin, dy: -BubbleFace.margin), seconds: seconds, in: window, owner: owner)
        NSAccessibility.post(element: window, notification: .announcementRequested,
                             userInfo: [.announcement: message, .priority: NSAccessibilityPriorityLevel.medium.rawValue])
    }

    /// The terminal left the window or gave the keyboard away.
    static func close(of owner: NSView) { if let current, current.owner === owner { current.close() } }

    private let panel: NSWindow
    private weak var owner: NSView?
    private var observers: [NSObjectProtocol] = []
    private var timing: Task<Void, Never>?

    private init(_ face: BubbleFace, at frame: NSRect, seconds: Double, in window: NSWindow, owner: NSView?) {
        self.owner = owner
        // A window of its own lies over the terminals, which are views of AppKit, and is never cut off by a pane.
        panel = NSWindow(contentRect: window.convertToScreen(frame), styleMask: [.borderless], backing: .buffered, defer: false)
        panel.isReleasedWhenClosed = false
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.ignoresMouseEvents = true
        panel.animationBehavior = .none
        panel.contentView = face
        // The system setting "Reduce motion" turns the fading off.
        let fades = !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        panel.alphaValue = fades ? 0 : 1
        window.addChildWindow(panel, ordered: .above)
        if fades { fade(to: 1, seconds: 0.16, .easeOut) }

        for name in [NSWindow.didResizeNotification, NSWindow.willCloseNotification] {
            observers.append(NotificationCenter.default.addObserver(forName: name, object: window, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.close() }
            })
        }
        timing = Task { [weak self] in
            try? await Task.sleep(for: .seconds(seconds + (fades ? 0.16 : 0)))
            guard !Task.isCancelled else { return }
            if fades {
                self?.fade(to: 0, seconds: 0.22, .easeIn)
                try? await Task.sleep(for: .milliseconds(220))
                guard !Task.isCancelled else { return }
            }
            self?.close()
        }
    }

    private func fade(to alpha: CGFloat, seconds: Double, _ curve: CAMediaTimingFunctionName) {
        NSAnimationContext.runAnimationGroup { context in
            context.duration = seconds
            context.timingFunction = CAMediaTimingFunction(name: curve)
            panel.animator().alphaValue = alpha
        }
    }

    private func close() {
        timing?.cancel()
        observers.forEach(NotificationCenter.default.removeObserver)
        observers = []
        panel.parent?.removeChildWindow(panel)
        panel.orderOut(nil)
        if Self.current === self { Self.current = nil }
    }
}

/// Draws the bubble: its body and tail as one outline, so that the colors and the shadow have no seam.
final class BubbleFace: NSView {
    /// The room around the bubble for its shadow.
    static let margin: CGFloat = 24

    /// The body with the tail.
    let bubble: NSSize
    let radius: CGFloat
    var tail: CGFloat = 0
    var pointsUp = false
    private let text: NSAttributedString
    private let textSize: NSSize
    private let start: NSColor, end: NSColor

    init(_ message: String, fontSize: CGFloat, palette: Palette, room: CGFloat) {
        let style = NSMutableParagraphStyle()
        style.alignment = .center
        style.lineBreakMode = .byWordWrapping
        let text = NSAttributedString(string: message, attributes: [
            .font: NSFont.systemFont(ofSize: fontSize), .foregroundColor: palette.rgb(.accentForeground).nsColor, .paragraphStyle: style,
        ])
        // A long message wraps instead of covering the terminal from side to side.
        let limit = min(max(room - 36, 40), 20 * fontSize)
        let measured = text.boundingRect(with: NSSize(width: limit, height: .greatestFiniteMagnitude), options: [.usesLineFragmentOrigin, .usesFontLeading]).size
        let textSize = NSSize(width: ceil(measured.width), height: ceil(measured.height))
        let body = textSize.height + 14
        let radius = min(16, body / 2)
        let bubble = NSSize(width: max(textSize.width + 28, 2 * radius + CopyBubble.tail.width), height: body + CopyBubble.tail.height)
        (self.text, self.textSize, self.radius, self.bubble) = (text, textSize, radius, bubble)
        (start, end) = (palette.rgb(.gradientStart).nsColor, palette.rgb(.gradientEnd).nsColor)
        super.init(frame: NSRect(x: 0, y: 0, width: bubble.width + 2 * Self.margin, height: bubble.height + 2 * Self.margin))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("Not used") }

    override var isFlipped: Bool { true }
    override var isOpaque: Bool { false }

    /// Drawn with the tail at the bottom, and mirrored when the bubble is below what it points at.
    private var outline: NSBezierPath {
        let (width, body, height, r) = (bubble.width, bubble.height - CopyBubble.tail.height, bubble.height, radius)
        // How far the control points of a quarter circle are from its corner.
        let c = r * 0.4477
        func at(_ x: CGFloat, _ y: CGFloat) -> NSPoint { NSPoint(x: Self.margin + x, y: Self.margin + (pointsUp ? height - y : y)) }
        let path = NSBezierPath()
        path.move(to: at(r, 0))
        path.line(to: at(width - r, 0))
        path.curve(to: at(width, r), controlPoint1: at(width - c, 0), controlPoint2: at(width, c))
        path.line(to: at(width, body - r))
        path.curve(to: at(width - r, body), controlPoint1: at(width, body - c), controlPoint2: at(width - c, body))
        path.line(to: at(tail + 10, body))
        path.curve(to: at(tail, height), controlPoint1: at(tail + 4, body), controlPoint2: at(tail + 3, height))
        path.curve(to: at(tail - 10, body), controlPoint1: at(tail - 3, height), controlPoint2: at(tail - 4, body))
        path.line(to: at(r, body))
        path.curve(to: at(0, body - r), controlPoint1: at(c, body), controlPoint2: at(0, body - c))
        path.line(to: at(0, r))
        path.curve(to: at(r, 0), controlPoint1: at(0, c), controlPoint2: at(c, 0))
        path.close()
        return path
    }

    override func draw(_ dirtyRect: NSRect) {
        let outline = outline
        let shadows: [(offset: CGFloat, blur: CGFloat, alpha: CGFloat)] = [(1, 2, 0.3), (5, 20, 0.4)]
        for layer in shadows {
            NSGraphicsContext.saveGraphicsState()
            let shadow = NSShadow()
            shadow.shadowColor = NSColor.black.withAlphaComponent(layer.alpha)
            // A shadow does not turn with a flipped view: down is negative.
            shadow.shadowOffset = NSSize(width: 0, height: -layer.offset)
            shadow.shadowBlurRadius = layer.blur
            shadow.set()
            start.setFill()
            outline.fill()
            NSGraphicsContext.restoreGraphicsState()
        }
        NSGraphicsContext.saveGraphicsState()
        outline.addClip()
        NSGradient(starting: start, ending: end)?.draw(in: NSRect(x: Self.margin, y: Self.margin, width: bubble.width, height: bubble.height), angle: 0)
        NSGraphicsContext.restoreGraphicsState()
        let top = Self.margin + (pointsUp ? CopyBubble.tail.height : 0)
        let body = bubble.height - CopyBubble.tail.height
        text.draw(with: NSRect(x: Self.margin + (bubble.width - textSize.width) / 2, y: top + (body - textSize.height) / 2, width: textSize.width, height: textSize.height),
                  options: [.usesLineFragmentOrigin, .usesFontLeading])
    }
}

/// Where a control of SwiftUI is in its window, for a bubble that points at it.
final class ViewPlace {
    weak var view: NSView?
}

struct PlaceReader: NSViewRepresentable {
    let place: ViewPlace

    /// Clicks go to the control it lies behind.
    private final class Marker: NSView {
        override func hitTest(_ point: NSPoint) -> NSView? { nil }
    }

    func makeNSView(context: Context) -> NSView {
        let view = Marker()
        place.view = view
        return view
    }

    func updateNSView(_ view: NSView, context: Context) { place.view = view }
}

extension TerminalSession {
    /// Copies the lines on show and says so under the button that was pressed. A blank screen leaves the clipboard alone,
    /// and a copy that failed is not announced.
    func copyScreen(under button: NSView?) {
        func say(_ message: String, seconds: Double) {
            guard let button, let window = button.window else { return Notices.shared.show(message, seconds: seconds) }
            CopyBubble.show(message, at: button.convert(button.bounds, to: nil), .below, gap: 2, seconds: seconds, in: window, owner: view)
        }
        let text = view.visibleText
        guard !text.isEmpty else { return say(T("복사할 출력이 없습니다.", "There is no output to copy."), seconds: 2) }
        guard Clipboard.put(text) else { return }
        say(T("현재 화면이 모두 복사되었습니다.", "The entire visible screen was copied."), seconds: 1)
    }
}
