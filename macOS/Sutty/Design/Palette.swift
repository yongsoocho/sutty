import AppKit
import SwiftUI

/// An opaque sRGB color. Theme arithmetic works on whole channel values, as on Windows, so both
/// apps derive the same colors.
struct RGB: Hashable {
    let red: UInt8
    let green: UInt8
    let blue: UInt8

    init(_ value: UInt32) {
        (red, green, blue) = (UInt8(value >> 16 & 0xFF), UInt8(value >> 8 & 0xFF), UInt8(value & 0xFF))
    }

    private init(red: UInt8, green: UInt8, blue: UInt8) { (self.red, self.green, self.blue) = (red, green, blue) }

    static let black = RGB(0x000000)
    static let white = RGB(0xFFFFFF)

    var hex: String { String(format: "#%02X%02X%02X", red, green, blue) }
    var nsColor: NSColor { NSColor(srgbRed: CGFloat(red) / 255, green: CGFloat(green) / 255, blue: CGFloat(blue) / 255, alpha: 1) }
    var color: Color { Color(nsColor: nsColor) }

    func mixed(_ other: RGB, _ amount: Double) -> RGB {
        let amount = min(max(amount, 0), 1)
        func channel(_ a: UInt8, _ b: UInt8) -> UInt8 {
            UInt8((Double(a) + (Double(b) - Double(a)) * amount).rounded(.toNearestOrEven))
        }
        return RGB(red: channel(red, other.red), green: channel(green, other.green), blue: channel(blue, other.blue))
    }

    /// WCAG contrast ratio.
    func contrast(_ other: RGB) -> Double {
        let (a, b) = (luminance, other.luminance)
        return (max(a, b) + 0.05) / (min(a, b) + 0.05)
    }

    /// Moves toward black or white until the color reaches a contrast against every surface.
    func readable(on surfaces: [RGB], _ minimum: Double) -> RGB {
        func isReadable(_ color: RGB) -> Bool { surfaces.allSatisfy { color.contrast($0) >= minimum } }
        if isReadable(self) { return self }
        func worst(_ color: RGB) -> Double { surfaces.map(color.contrast).min() ?? 0 }
        let target = worst(.black) >= worst(.white) ? RGB.black : .white
        return (1...255).lazy.map { mixed(target, Double($0) / 255) }.first(where: isReadable) ?? target
    }

    /// Perceptual OKLab distance times 100. About 2 is a just noticeable step between surfaces.
    func difference(_ other: RGB) -> Double {
        let (a, b) = (oklab, other.oklab)
        return 100 * ((a.0 - b.0) * (a.0 - b.0) + (a.1 - b.1) * (a.1 - b.1) + (a.2 - b.2) * (a.2 - b.2)).squareRoot()
    }

    private var luminance: Double {
        0.2126 * Self.linear(red) + 0.7152 * Self.linear(green) + 0.0722 * Self.linear(blue)
    }

    private var oklab: (Double, Double, Double) {
        let (r, g, b) = (Self.linear(red), Self.linear(green), Self.linear(blue))
        let l = cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
        let m = cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
        let s = cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s)
    }

    private static let linearValues: [Double] = (0...255).map {
        let value = Double($0) / 255
        return value <= 0.04045 ? value / 12.92 : pow((value + 0.055) / 1.055, 2.4)
    }

    private static func linear(_ channel: UInt8) -> Double { linearValues[Int(channel)] }
}

/// The colors of the window, derived from a theme by the rules of Sutty for Windows.
struct Palette {
    enum Role: String, CaseIterable {
        case appBg, panelBg, sidePanelBg, railBg, cardBg, activeTabBg, cardBgHover, shellBorder, cardBorder
        case inputBg, inputBorder, pillBg, selectionBg, selectionBgHover, divider, outputGuide
        case textPrimary, textMuted, textFaint, textPlaceholder
        case accentBlue, accentTeal, accentViolet, selectionForeground, accentForeground
        case terminalBg, terminalFg
        case statusGreen, statusAmber, statusRed, statusIdle
        case statusGreenBg, statusAmberBg, statusRedBg, statusIdleBg
        case gradientStart, gradientEnd, gradientHoverStart, gradientHoverEnd
        case controlAccentFill, controlAccentFillHover
    }

    let theme: ThemeDefinition
    let colors: [Role: RGB]

    func rgb(_ role: Role) -> RGB { colors[role] ?? .black }
    subscript(_ role: Role) -> Color { colors[role]?.color ?? .clear }

    var accentGradient: LinearGradient { gradient(.gradientStart, .gradientEnd, .leading, .trailing) }
    var accentGradientHover: LinearGradient { gradient(.gradientHoverStart, .gradientHoverEnd, .leading, .trailing) }
    var accentIndicator: LinearGradient { gradient(.gradientStart, .gradientEnd, .top, .bottom) }
    var logoGradient: LinearGradient {
        gradient(.gradientStart, .gradientEnd, UnitPoint(x: 0.08, y: 1), UnitPoint(x: 0.92, y: 0))
    }

    private func gradient(_ first: Role, _ second: Role, _ start: UnitPoint, _ end: UnitPoint) -> LinearGradient {
        LinearGradient(colors: [self[first], self[second]], startPoint: start, endPoint: end)
    }

    private static var cache: [String: Palette] = [:]

    @MainActor
    static func of(_ theme: ThemeDefinition) -> Palette {
        if let known = cache[theme.id] { return known }
        let palette = Palette(theme)
        cache[theme.id] = palette
        return palette
    }

    init(_ theme: ThemeDefinition) {
        self.theme = theme
        let (bg, fg, isDark) = (theme.background, theme.foreground, theme.isDark)
        var colors: [Role: RGB] = [:]
        func set(_ role: Role, _ derived: RGB) { colors[role] = theme.overrides[role] ?? derived }

        set(.panelBg, bg)
        set(.appBg, isDark ? bg.mixed(.black, 0.14) : Self.separate(bg, fg, 0.035, 2.5, [bg]))
        set(.sidePanelBg, bg.mixed(fg, isDark ? 0.035 : 0.015))
        set(.cardBg, bg.mixed(fg, isDark ? 0.055 : 0.01))
        set(.cardBgHover, Self.separate(bg, fg, isDark ? 0.085 : 0.055, 2.2, [colors[.cardBg]!]))
        set(.activeTabBg, bg.mixed(fg, isDark ? 0.065 : 0.01))
        set(.inputBg, bg.mixed(.black, isDark ? 0.08 : 0))
        set(.pillBg, bg.mixed(fg, isDark ? 0.07 : 0.045))
        set(.cardBorder, bg.mixed(fg, 0.22))
        set(.shellBorder, bg.mixed(fg, 0.15))
        set(.divider, bg.mixed(fg, 0.13))
        set(.outputGuide, bg.mixed(fg, 0.16))
        colors[.terminalBg] = bg
        colors[.terminalFg] = fg

        let rail = theme.overrides[.railBg] ?? colors[.appBg]!
        colors[.railBg] = rail
        let buttonText: RGB = isDark ? .black : .white
        let away: RGB = isDark ? .white : .black
        colors[.accentForeground] = buttonText
        let start = theme.gradientStart.readable(on: [buttonText], 4.5)
        let end = theme.gradientEnd.readable(on: [buttonText], 4.5)
        (colors[.gradientStart], colors[.gradientEnd]) = Self.readableGradient(start, end, text: buttonText, away: away)
        (colors[.gradientHoverStart], colors[.gradientHoverEnd]) = Self.readableGradient(
            start.mixed(away, 0.08).readable(on: [buttonText], 4.5), end.mixed(away, 0.08).readable(on: [buttonText], 4.5),
            text: buttonText, away: away)

        // Selection sits on the rail, on panels and in lists, so it must stand apart from all three.
        set(.selectionBg, Self.separate(rail, theme.gradientStart, isDark ? 0.12 : 0.08, 3, [rail, bg, colors[.cardBg]!]))
        set(.selectionBgHover, Self.separate(colors[.selectionBg]!, theme.gradientStart, 0.04, 1.5, [colors[.selectionBg]!]))
        let green = RGB(isDark ? 0x66D9A6 : 0x18794E)
        let amber = RGB(isDark ? 0xF6C76A : 0x9A6700)
        let red = RGB(isDark ? 0xFF7B86 : 0xCF222E)
        colors[.statusGreenBg] = colors[.panelBg]!.mixed(green, 0.08)
        colors[.statusAmberBg] = colors[.panelBg]!.mixed(amber, 0.08)
        colors[.statusRedBg] = colors[.panelBg]!.mixed(red, 0.08)
        colors[.statusIdleBg] = colors[.pillBg]
        let surfaces = [Role.appBg, .panelBg, .sidePanelBg, .cardBg, .cardBgHover, .activeTabBg, .inputBg, .pillBg, .selectionBg,
                        .selectionBgHover, .statusGreenBg, .statusAmberBg, .statusRedBg, .statusIdleBg, .railBg].map { colors[$0]! }

        let primary = theme.overrides[.textPrimary] ?? fg
        colors[.textPrimary] = primary.readable(on: surfaces, 7)
        colors[.textFaint] = bg.mixed(primary, 0.59).readable(on: surfaces, 4.5)
        // Contrast correction pushes both secondary tones to nearly one color; keep a visible step.
        colors[.textMuted] = Self.separate(
            bg.mixed(primary, 0.74).readable(on: surfaces, 5), colors[.textPrimary]!, 0, 3.5, [colors[.textFaint]!])
        colors[.textPlaceholder] = colors[.textFaint]
        colors[.statusIdle] = colors[.textFaint]
        colors[.accentBlue] = theme.accent.readable(on: surfaces, 4.5)
        colors[.accentTeal] = theme.secondaryAccent.readable(on: surfaces, 4.5)
        colors[.accentViolet] = theme.violet.readable(on: surfaces, 4.5)
        colors[.selectionForeground] = (theme.overrides[.selectionForeground] ?? theme.gradientEnd).readable(on: surfaces, 4.5)
        colors[.statusGreen] = green.readable(on: surfaces, 4.5)
        colors[.statusAmber] = amber.readable(on: surfaces, 4.5)
        colors[.statusRed] = red.readable(on: surfaces, 4.5)
        colors[.inputBorder] = colors[.cardBorder]!.readable(on: [colors[.inputBg]!, colors[.cardBg]!, colors[.cardBgHover]!], 3)
        colors[.controlAccentFill] = colors[.gradientStart]
        colors[.controlAccentFillHover] = colors[.gradientHoverStart]
        self.colors = colors
    }

    /// The accent tint behind selected terminal text. It backs off when it would wash the text out.
    static func terminalSelection(_ theme: ThemeDefinition) -> RGB {
        for percent in stride(from: 30, to: 12, by: -1) {
            let candidate = theme.background.mixed(theme.accent, Double(percent) / 100)
            if theme.foreground.contrast(candidate) >= 4.5 { return candidate }
        }
        return theme.background.mixed(theme.accent, 0.12)
    }

    private static func separate(_ from: RGB, _ toward: RGB, _ amount: Double, _ minimum: Double, _ neighbors: [RGB]) -> RGB {
        var amount = amount
        while amount < 1 {
            let candidate = from.mixed(toward, amount)
            if neighbors.allSatisfy({ candidate.difference($0) >= minimum }) { return candidate }
            amount += 0.005
        }
        return toward
    }

    /// Lightens or darkens both ends until button text is readable at every point between them.
    private static func readableGradient(_ start: RGB, _ end: RGB, text: RGB, away: RGB) -> (RGB, RGB) {
        for step in 0...255 {
            let (x, y) = (start.mixed(away, Double(step) / 255), end.mixed(away, Double(step) / 255))
            if (0...100).allSatisfy({ text.contrast(x.mixed(y, Double($0) / 100)) >= 4.6 }) { return (x, y) }
        }
        return (start, end)
    }
}

private struct PaletteKey: EnvironmentKey {
    static let defaultValue = Palette(ThemeCatalog.presets[0])
}

extension EnvironmentValues {
    var palette: Palette {
        get { self[PaletteKey.self] }
        set { self[PaletteKey.self] = newValue }
    }
}
