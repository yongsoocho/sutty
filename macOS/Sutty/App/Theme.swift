import AppKit
import SwiftUI

/// The two default palettes of Sutty for Windows: Dark (Deep Field) and Light (Deep Field Light).
/// The colors are written out here because the two apps share no source.
struct Theme {
    let background: UInt32
    let foreground: UInt32
    let accent: UInt32
    let selection: UInt32
    let window: UInt32
    let rail: UInt32
    let activeTab: UInt32
    let pill: UInt32
    let primaryText: UInt32
    let ansi: [UInt32]

    static let dark = Theme(
        background: 0x0A0D10, foreground: 0x9FB0C0, accent: 0x2BC7B5, selection: 0x144541,
        window: 0x0B0E11, rail: 0x0E1216, activeTab: 0x151B22, pill: 0x12171D, primaryText: 0xE8EDF2,
        ansi: [0x111827, 0xFF6B7A, 0x66D9A6, 0xF6C76A, 0x72A7FF, 0xC792EA, 0x6EE7D8, 0xD7E2F0,
               0x637083, 0xFF8793, 0x83E6BB, 0xFFDC8A, 0x93BDFF, 0xDDB3F4, 0x99F6E4, 0xFFFFFF])

    static let light = Theme(
        background: 0xFFFFFF, foreground: 0x48545F, accent: 0x0FA396, selection: 0xB7E3DF,
        window: 0xEDF0F3, rail: 0xE4E9EE, activeTab: 0xFFFFFF, pill: 0xEDF0F3, primaryText: 0x1C2530,
        ansi: [0x000000, 0xCD3131, 0x008000, 0x795E26, 0x0451A5, 0xBC05BC, 0x0598BC, 0x555555,
               0x666666, 0xCD3131, 0x008000, 0x795E26, 0x0451A5, 0xBC05BC, 0x0598BC, 0xA5A5A5])

    static func matching(_ appearance: NSAppearance) -> Theme {
        appearance.bestMatch(from: [.aqua, .darkAqua]) == .aqua ? light : dark
    }

    static func matching(_ scheme: ColorScheme) -> Theme { scheme == .light ? light : dark }
}

extension NSColor {
    convenience init(rgb: UInt32) {
        self.init(srgbRed: CGFloat(rgb >> 16 & 0xFF) / 255, green: CGFloat(rgb >> 8 & 0xFF) / 255,
                  blue: CGFloat(rgb & 0xFF) / 255, alpha: 1)
    }
}

extension Color {
    init(rgb: UInt32) { self.init(nsColor: NSColor(rgb: rgb)) }
}
