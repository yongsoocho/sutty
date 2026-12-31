import Foundation

/// The size and the place of the window when the app starts.
enum WindowSize {
    /// What the window opens with until the user gives it a size.
    static let standard = CGSize(width: 1920, height: 1080)
    static let least = CGSize(width: 720, height: 480)

    /// A size the user chose stays as it is. Without one the window opens at the standard size.
    /// Both give way to a screen that has less room.
    static func first(width: Int, height: Int, screen: CGSize?) -> CGSize {
        var size = width > 0 && height > 0 ? CGSize(width: width, height: height) : standard
        if let screen, screen.width > 0, screen.height > 0 {
            size = CGSize(width: min(size.width, screen.width), height: min(size.height, screen.height))
        }
        return CGSize(width: max(size.width, least.width), height: max(size.height, least.height))
    }

    /// Moves a window that reaches past the usable part of its screen back inside it, and makes it smaller if it must.
    static func placed(_ frame: CGRect, in screen: CGRect) -> CGRect {
        let size = CGSize(width: min(frame.width, screen.width), height: min(frame.height, screen.height))
        let x = max(screen.minX, min(frame.minX, screen.maxX - size.width))
        let y = max(screen.minY, min(frame.minY, screen.maxY - size.height))
        return CGRect(x: x, y: y, width: size.width, height: size.height)
    }
}
