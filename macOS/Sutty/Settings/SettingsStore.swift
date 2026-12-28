import Foundation

/// Where Sutty keeps its files: ~/Library/Application Support/Sutty.
/// SUTTY_DATA points tests and a second copy at a folder of their own.
enum AppFolder {
    static let url = location(ProcessInfo.processInfo.environment)

    /// macOS starts the app that hosts unit tests this way.
    static func isTestHost(_ environment: [String: String]) -> Bool {
        ["XCTestConfigurationFilePath", "XCTestBundlePath", "XCTestSessionIdentifier"].contains { environment[$0] != nil }
    }

    /// A test never gets the user's own files, whoever starts it and however.
    static func location(_ environment: [String: String]) -> URL {
        if let path = environment["SUTTY_DATA"], !path.isEmpty { return URL(fileURLWithPath: path, isDirectory: true) }
        if isTestHost(environment) {
            return FileManager.default.temporaryDirectory.appendingPathComponent("sutty-tests-\(ProcessInfo.processInfo.processIdentifier)", isDirectory: true)
        }
        return FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Sutty", isDirectory: true)
    }

    static func file(_ name: String) -> URL { url.appendingPathComponent(name) }

    /// Writes the whole file or leaves the old one. Only this user can read it.
    static func write(_ data: Data, to file: URL) throws {
        let folder = file.deletingLastPathComponent()
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true,
                                                attributes: [.posixPermissions: 0o700])
        try data.write(to: file, options: .atomic)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
    }
}

/// The settings in use. Every change is saved shortly after it is made.
@MainActor
final class SettingsStore: ObservableObject {
    static let shared = SettingsStore()
    static let file = AppFolder.file("settings.json")

    enum Status: Equatable {
        case unchanged, saving, saved
        /// True if the user may not write the file.
        case failed(isDenied: Bool)
    }

    @Published private(set) var current: AppSettings
    @Published private(set) var status = Status.unchanged

    private let file: URL
    private var pending: DispatchWorkItem?

    init(file: URL = SettingsStore.file) {
        self.file = file
        current = (try? Data(contentsOf: file)).flatMap(AppSettings.read) ?? AppSettings().normalized
    }

    func change(_ body: (inout AppSettings) -> Void) {
        var changed = current
        body(&changed)
        changed = changed.normalized
        guard changed != current else { return }
        current = changed
        pending?.cancel()
        let work = DispatchWorkItem { [weak self] in _ = self?.save() }
        pending = work
        status = .saving
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.4, execute: work)
    }

    /// Also called at quit, so a change made just before is not lost.
    @discardableResult
    func save() -> Bool {
        pending?.cancel()
        pending = nil
        do {
            try AppFolder.write(AppSettings.encoder.encode(current), to: file)
            status = .saved
            return true
        } catch {
            let codes: [CocoaError.Code] = [.fileWriteNoPermission, .fileReadNoPermission]
            status = .failed(isDenied: (error as? CocoaError).map { codes.contains($0.code) } ?? false)
            return false
        }
    }

    /// Back to the defaults. If they cannot be written, the current settings stay.
    func reset() -> Bool {
        let previous = current
        current = AppSettings().normalized
        guard save() else {
            current = previous
            return false
        }
        return true
    }
}

/// Picks the text for the language chosen in Settings, which can differ from the system language.
@MainActor
func T(_ korean: String, _ english: String) -> String {
    SettingsStore.shared.current.language == "en" ? english : korean
}

extension SettingsStore {
    /// The menus and panels that macOS adds speak the language chosen in Sutty, not that of the Mac. A new choice shows after a
    /// restart. Nothing is stored, and new shells keep the language of the Mac. The first look into the bundle settles the
    /// language, so this has to come before it.
    func useLanguageForMenus() {
        _ = ShellConfiguration.systemLanguage
        var arguments = UserDefaults.standard.volatileDomain(forName: UserDefaults.argumentDomain)
        arguments["AppleLanguages"] = [current.language]
        UserDefaults.standard.setVolatileDomain(arguments, forName: UserDefaults.argumentDomain)
    }
}
