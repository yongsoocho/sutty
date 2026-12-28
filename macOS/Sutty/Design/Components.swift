import SwiftUI

// The controls of Sutty for Windows, drawn with the current palette.

struct SuttyButton: ButtonStyle {
    enum Kind { case standard, accent, subtle, selected, icon, iconPlain, iconSelected, danger }

    var kind = Kind.standard
    var height: CGFloat? = 32
    var fills = false
    @Environment(\.palette) private var palette
    @Environment(\.isEnabled) private var isEnabled
    @State private var isHovered = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 12, weight: kind == .accent ? .semibold : .regular))
            .lineLimit(1)
            .foregroundStyle(foreground)
            .padding(.horizontal, isIcon ? 0 : 11)
            .frame(maxWidth: fills ? .infinity : nil)
            .frame(width: isIcon ? height : nil, height: height)
            .background(background(configuration.isPressed), in: RoundedRectangle(cornerRadius: 7))
            .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(border))
            .contentShape(Rectangle())
            .opacity(isEnabled ? 1 : 0.45)
            .onHover { isHovered = $0 }
    }

    private var isIcon: Bool { kind == .icon || kind == .iconPlain || kind == .iconSelected }

    private var foreground: Color {
        switch kind {
        case .accent: palette[.accentForeground]
        case .danger: palette[.statusRed]
        default: palette[.textPrimary]
        }
    }

    private var border: Color {
        switch kind {
        case .accent, .subtle, .iconPlain: .clear
        case .selected, .iconSelected: palette[.accentBlue]
        case .icon: palette[.inputBorder]
        default: palette[.cardBorder]
        }
    }

    private func background(_ isPressed: Bool) -> AnyShapeStyle {
        switch kind {
        case .accent: AnyShapeStyle(isHovered && !isPressed ? palette.accentGradientHover : palette.accentGradient)
        case .subtle, .iconPlain: AnyShapeStyle(isPressed ? palette[.pillBg] : isHovered ? palette[.cardBgHover] : .clear)
        case .selected, .iconSelected: AnyShapeStyle(isHovered ? palette[.selectionBgHover] : palette[.selectionBg])
        default: AnyShapeStyle(isPressed ? palette[.pillBg] : isHovered ? palette[.cardBgHover] : palette[.cardBg])
        }
    }
}

extension ButtonStyle where Self == SuttyButton {
    static var sutty: SuttyButton { SuttyButton() }
    static func sutty(_ kind: SuttyButton.Kind, height: CGFloat? = 32, fills: Bool = false) -> SuttyButton {
        SuttyButton(kind: kind, height: height, fills: fills)
    }
}

/// A text or password field in the shape of the Windows form inputs.
struct Field: View {
    let placeholder: String
    @Binding var text: String
    var isSecret = false
    var isMonospaced = false
    var axis = Axis.horizontal
    var size: CGFloat = 12.5
    var onSubmit: () -> Void = {}
    @Environment(\.palette) private var palette
    @FocusState private var isFocused: Bool

    init(_ placeholder: String, text: Binding<String>, isSecret: Bool = false, isMonospaced: Bool = false,
         axis: Axis = .horizontal, size: CGFloat = 12.5, onSubmit: @escaping () -> Void = {}) {
        self.placeholder = placeholder
        _text = text
        self.isSecret = isSecret
        self.isMonospaced = isMonospaced
        self.axis = axis
        self.size = size
        self.onSubmit = onSubmit
    }

    var body: some View {
        Group {
            if isSecret {
                SecureField("", text: $text, prompt: prompt)
            } else {
                TextField("", text: $text, prompt: prompt, axis: axis)
            }
        }
        .textFieldStyle(.plain)
        .labelsHidden()
        .font(.system(size: size, design: isMonospaced ? .monospaced : .default))
        .foregroundStyle(palette[.textPrimary])
        .focused($isFocused)
        .onSubmit(onSubmit)
        .padding(.horizontal, 10)
        .padding(.vertical, 6)
        .frame(minHeight: size > 13 ? 40 : 34)
        .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 7))
        .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[isFocused ? .accentBlue : .inputBorder]))
        .contentShape(Rectangle())
        .onTapGesture { isFocused = true }
        .accessibilityLabel(placeholder)
    }

    private var prompt: Text { Text(verbatim: placeholder).foregroundColor(palette[.textPlaceholder]) }
}

/// A square button with a symbol. The name is its tooltip and what a screen reader says.
struct IconButton: View {
    let symbol: String
    let name: String
    var size: CGFloat = 30
    var fontSize: CGFloat = 12
    var kind = SuttyButton.Kind.icon
    var role: Palette.Role?
    let action: () -> Void
    @Environment(\.palette) private var palette

    init(_ symbol: String, _ name: String, size: CGFloat = 30, fontSize: CGFloat = 12, isOn: Bool = false, isPlain: Bool = false, role: Palette.Role? = nil,
         action: @escaping () -> Void) {
        (self.symbol, self.name, self.size, self.fontSize, self.role, self.action) = (symbol, name, size, fontSize, role, action)
        kind = isOn ? .iconSelected : isPlain ? .iconPlain : .icon
    }

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: fontSize, weight: .medium)).foregroundStyle(palette[role ?? .textPrimary])
        }
        .buttonStyle(.sutty(kind, height: size))
        .named(name)
    }
}

/// A menu that looks like an `IconButton`.
struct IconMenu<Content: View>: View {
    let symbol: String
    let name: String
    var size: CGFloat = 30
    var kind = SuttyButton.Kind.icon
    @ViewBuilder let content: Content
    @Environment(\.palette) private var palette

    var body: some View {
        Menu { content } label: { Image(systemName: symbol).font(.system(size: 12, weight: .medium)).foregroundStyle(palette[.textPrimary]) }
            .menuStyle(.button).buttonStyle(.sutty(kind, height: size)).menuIndicator(.hidden).fixedSize().named(name)
    }
}

/// How far something is. Without a value it only shows that something happens.
struct ProgressLine: View {
    let fraction: Double?
    var height: CGFloat = 4
    @Environment(\.palette) private var palette

    var body: some View {
        GeometryReader { space in
            ZStack(alignment: .leading) {
                Capsule().fill(palette[.pillBg])
                if let fraction { Capsule().fill(palette[.accentTeal]).frame(width: space.size.width * min(max(fraction, 0), 1)) } else {
                    TimelineView(.animation) { time in
                        let phase = time.date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 1.4) / 1.4
                        Capsule().fill(palette[.accentTeal]).frame(width: space.size.width * 0.3).offset(x: space.size.width * (phase * 1.3 - 0.3))
                    }
                }
            }
            .clipShape(Capsule())
        }
        .frame(height: height)
        .accessibilityElement()
        .accessibilityLabel(T("진행률", "Progress"))
        .accessibilityValue(fraction.map { "\(Int($0 * 100))%" } ?? "")
    }
}

/// A drop-down list. The menu itself is the system's.
struct Choice<Value: Hashable>: View {
    @Binding var selection: Value
    let options: [(value: Value, title: String)]
    var label = ""
    var isSmall = false
    @Environment(\.palette) private var palette

    var body: some View {
        Menu {
            ForEach(options, id: \.value) { option in
                Toggle(isOn: Binding(get: { selection == option.value }, set: { if $0 { selection = option.value } })) {
                    Text(verbatim: option.title)
                }
            }
        } label: {
            HStack(spacing: 6) {
                Text(verbatim: options.first { $0.value == selection }?.title ?? "")
                    .font(.system(size: isSmall ? 10 : 12.5))
                    .lineLimit(1)
                Spacer(minLength: 4)
                Image(systemName: "chevron.down").font(.system(size: 9, weight: .semibold)).foregroundStyle(palette[.textMuted])
            }
            .foregroundStyle(palette[.textPrimary])
            .padding(.horizontal, isSmall ? 7 : 10)
            .frame(height: isSmall ? 28 : 34)
            .frame(maxWidth: .infinity)
            .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 7))
            .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.inputBorder]))
            .contentShape(Rectangle())
        }
        .menuStyle(.button)
        .buttonStyle(.plain)
        .menuIndicator(.hidden)
        .accessibilityLabel(label.isEmpty ? (options.first { $0.value == selection }?.title ?? "") : label)
        .accessibilityValue(options.first { $0.value == selection }?.title ?? "")
    }
}

/// The small label above a form input.
struct FormLabel: View {
    let text: String
    @Environment(\.palette) private var palette
    init(_ text: String) { self.text = text }

    var body: some View {
        Text(verbatim: text)
            .font(.system(size: 10.5, weight: .semibold))
            .kerning(0.6)
            .foregroundStyle(palette[.textFaint])
    }
}

struct Labeled<Content: View>: View {
    let label: String
    @ViewBuilder let content: Content
    init(_ label: String, @ViewBuilder content: () -> Content) {
        self.label = label
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            FormLabel(label)
            content
        }
    }
}

/// Secondary text that wraps.
struct Note: View {
    let text: String
    var role = Palette.Role.textMuted
    var size: CGFloat = 11
    @Environment(\.palette) private var palette
    init(_ text: String, _ role: Palette.Role = .textMuted, size: CGFloat = 11) {
        (self.text, self.role, self.size) = (text, role, size)
    }

    var body: some View {
        Text(verbatim: text)
            .font(.system(size: size))
            .foregroundStyle(palette[role])
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
    }
}

struct Title: View {
    let text: String
    var size: CGFloat = 16
    @Environment(\.palette) private var palette
    init(_ text: String, size: CGFloat = 16) { (self.text, self.size) = (text, size) }

    var body: some View {
        Text(verbatim: text).font(.system(size: size, weight: .semibold)).foregroundStyle(palette[.textPrimary])
    }
}

struct Check: View {
    let title: String
    @Binding var isOn: Bool
    @Environment(\.palette) private var palette
    init(_ title: String, isOn: Binding<Bool>) {
        self.title = title
        _isOn = isOn
    }

    var body: some View {
        Toggle(isOn: $isOn) {
            Text(verbatim: title).font(.system(size: 12)).foregroundStyle(palette[.textPrimary])
                .fixedSize(horizontal: false, vertical: true)
        }
        .toggleStyle(.checkbox)
        .tint(palette[.controlAccentFill])
    }
}

/// A header that opens and closes what is below it.
struct Expander<Content: View>: View {
    let title: String
    @Binding var isOpen: Bool
    @ViewBuilder let content: Content
    @Environment(\.palette) private var palette

    init(_ title: String, isOpen: Binding<Bool>, @ViewBuilder content: () -> Content) {
        self.title = title
        _isOpen = isOpen
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Button { isOpen.toggle() } label: {
                HStack {
                    Text(verbatim: title).font(.system(size: 12)).foregroundStyle(palette[.textMuted])
                    Spacer()
                    Image(systemName: isOpen ? "chevron.up" : "chevron.down")
                        .font(.system(size: 10, weight: .semibold)).foregroundStyle(palette[.textMuted])
                }
                .padding(.horizontal, 12)
                .frame(minHeight: 40)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityValue(isOpen ? T("열림", "Expanded") : T("닫힘", "Collapsed"))
            if isOpen {
                Rectangle().fill(palette[.cardBorder]).frame(height: 1)
                content.padding(12).frame(maxWidth: .infinity, alignment: .leading).background(palette[.panelBg])
            }
        }
        .background(palette[.cardBg])
        .clipShape(RoundedRectangle(cornerRadius: 7))
        .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.cardBorder]))
    }
}

extension View {
    func card(_ role: Palette.Role = .cardBg, padding: CGFloat = 12, radius: CGFloat = 10) -> some View {
        modifier(CardModifier(role: role, padding: padding, radius: radius))
    }

    /// A tooltip that is also what a screen reader says.
    func named(_ name: String) -> some View { help(name).accessibilityLabel(name) }
}

private struct CardModifier: ViewModifier {
    let role: Palette.Role
    let padding: CGFloat
    let radius: CGFloat
    @Environment(\.palette) private var palette

    func body(content: Content) -> some View {
        content
            .padding(padding)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(palette[role], in: RoundedRectangle(cornerRadius: radius))
            .overlay(RoundedRectangle(cornerRadius: radius).strokeBorder(palette[.cardBorder]))
    }
}

/// Rounded text with a tinted background: a state, a tag or a count.
struct Pill: View {
    enum Tone {
        case green, amber, red, idle, selection
        var role: Palette.Role {
            switch self {
            case .green: .statusGreen
            case .amber: .statusAmber
            case .red: .statusRed
            case .idle: .statusIdle
            case .selection: .selectionForeground
            }
        }
    }

    let text: String
    var tone = Tone.idle
    var size: CGFloat = 10.5
    @Environment(\.palette) private var palette
    init(_ text: String, _ tone: Tone = .idle, size: CGFloat = 10.5) { (self.text, self.tone, self.size) = (text, tone, size) }

    var body: some View {
        let foreground = tone.role
        let background: Palette.Role = switch tone {
        case .green: .statusGreenBg
        case .amber: .statusAmberBg
        case .red: .statusRedBg
        case .idle: .statusIdleBg
        case .selection: .selectionBg
        }
        Text(verbatim: text)
            .font(.system(size: size, weight: .semibold))
            .lineLimit(1)
            .foregroundStyle(palette[foreground])
            .padding(.horizontal, 8)
            .padding(.vertical, 2)
            .background(palette[background], in: Capsule())
    }
}

/// Puts items side by side and starts a new row when the width runs out.
struct FlowLayout: Layout {
    var spacing: CGFloat = 6
    var rowSpacing: CGFloat = 6

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let rows = arrange(subviews, width: proposal.width ?? .infinity)
        return CGSize(width: proposal.width ?? rows.map(\.width).max() ?? 0,
                      height: rows.map(\.height).reduce(0, +) + rowSpacing * CGFloat(max(0, rows.count - 1)))
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        var y = bounds.minY
        for row in arrange(subviews, width: bounds.width) {
            var x = bounds.minX
            for (index, size) in row.items {
                subviews[index].place(at: CGPoint(x: x, y: y + (row.height - size.height) / 2),
                                      proposal: ProposedViewSize(width: min(size.width, bounds.width), height: size.height))
                x += size.width + spacing
            }
            y += row.height + rowSpacing
        }
    }

    private struct Row {
        var items: [(Int, CGSize)] = []
        var width: CGFloat = 0
        var height: CGFloat = 0
    }

    private func arrange(_ subviews: Subviews, width: CGFloat) -> [Row] {
        var rows = [Row()]
        for index in subviews.indices {
            let size = subviews[index].sizeThatFits(.unspecified)
            if !rows[rows.count - 1].items.isEmpty, rows[rows.count - 1].width + spacing + size.width > width { rows.append(Row()) }
            let gap = rows[rows.count - 1].items.isEmpty ? 0 : spacing
            rows[rows.count - 1].items.append((index, size))
            rows[rows.count - 1].width += gap + size.width
            rows[rows.count - 1].height = max(rows[rows.count - 1].height, size.height)
        }
        return rows
    }
}

struct HeaderDot: View {
    var role = Palette.Role.accentTeal
    @Environment(\.palette) private var palette
    var body: some View { Circle().fill(palette[role]).frame(width: 7, height: 7).accessibilityHidden(true) }
}

struct Line: View {
    var role = Palette.Role.shellBorder
    @Environment(\.palette) private var palette
    var body: some View { Rectangle().fill(palette[role]).frame(height: 1).accessibilityHidden(true) }
}

/// The Sutty mark: a rounded square with the wordmark cut out, in the theme's gradient, with the
/// light edge of the app icon.
struct Logo: View {
    @Environment(\.palette) private var palette
    var body: some View {
        LogoShape().fill(palette.logoGradient, style: FillStyle(eoFill: true))
            .overlay {
                GeometryReader { area in
                    RoundedRectangle(cornerRadius: min(area.size.width, area.size.height) * 20 / 208)
                        .strokeBorder(Self.rim, lineWidth: 1)
                }
            }
            .accessibilityElement()
            .accessibilityLabel("Sutty")
            .accessibilityAddTraits(.isImage)
    }

    private static let rim = LinearGradient(
        stops: [
            .init(color: .white.opacity(0.40), location: 0),
            .init(color: .white.opacity(0.12), location: 0.3),
            .init(color: .white.opacity(0.05), location: 0.75),
            .init(color: .white.opacity(0.22), location: 1),
        ],
        startPoint: .top, endPoint: .bottom)
}

private struct LogoShape: Shape {
    /// The wordmark in the 208-point square of the logo, as move, line, curve and quadratic steps.
    private static let steps = """
    M75.6 121 L65 121 C64 117 62 116 58.5 116 C55 116 53 117 53 119 C53 124 76.6 120 76.6 136 C76.6 144 70 149.3 59 149.3
    C48 149.3 41 144 40.7 135 L52 135 C52 139 55 140.7 59 140.7 C63 140.7 65.5 139 65.5 137 C65.5 131 42 136 42 120
    C42 112 49 107 59 107 C69 107 75 112 75.6 121 Z
    M80.6 108 L91.6 108 L91.6 131.5 C91.6 137 94 139.5 98.4 139.5 C104 139.5 107 136 107 130 L107 108 L118 108 L118 148 L107 148
    L107 145 C104 148 101 149 96 149 C86 149 80.6 143 80.6 133 Z
    M121.4 108 L127.4 108 L127.4 97 L138.3 93.8 L138.3 108 L151.5 108 L151.5 97 L162.4 93.8 L162.4 108 L171 108 L171 117.4
    L162.4 117.4 L162.4 134 Q162.4 140 172 138.8 L172 148 Q151.5 152 151.5 135 L151.5 117.4 L138.3 117.4 L138.3 134
    Q138.3 140 148 138.8 L148 148 Q127.4 152 127.4 135 L127.4 117.4 L121.4 117.4 Z
    M174 108 L185.3 108 L194.7 132.3 L203.8 108 L215.3 108 L193.8 162 L182.5 162 L188.7 146 Z
    """

    private static let word: Path = {
        var path = Path()
        let scanner = Scanner(string: steps)
        func point() -> CGPoint { CGPoint(x: scanner.scanDouble() ?? 0, y: scanner.scanDouble() ?? 0) }
        while let step = scanner.scanCharacter() {
            switch step {
            case "M": path.move(to: point())
            case "L": path.addLine(to: point())
            case "Q": let control = point(); path.addQuadCurve(to: point(), control: control)
            case "C": let (first, second) = (point(), point()); path.addCurve(to: point(), control1: first, control2: second)
            default: path.closeSubpath()
            }
        }
        return path
    }()

    func path(in rect: CGRect) -> Path {
        var path = Path(roundedRect: CGRect(x: 24, y: 24, width: 208, height: 208), cornerRadius: 20)
        path.addPath(Self.word)
        let scale = min(rect.width, rect.height) / 208
        return path.applying(CGAffineTransform(translationX: rect.minX, y: rect.minY).scaledBy(x: scale, y: scale).translatedBy(x: -24, y: -24))
    }
}
