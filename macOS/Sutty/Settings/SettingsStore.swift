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

    /// Whether a file could not be read because it is not there. Any other failure can hide a sound file.
    static func isMissing(_ error: Error) -> Bool {
        let error = error as NSError
        return error.domain == NSCocoaErrorDomain && [NSFileReadNoSuchFileError, NSFileNoSuchFileError].contains(error.code)
    }

    /// Keeps every other Sutty from replacing this file. The lock is a file beside it, because
    /// replacing the file itself would release a lock on it. Give the result to `unlock`.
    /// Another Sutty holds it for as long as it takes to save a small file. If it keeps it longer, it is stuck,
    /// and this throws `CocoaError.fileLocking` instead of waiting along: the caller can be the main thread.
    static func lock(_ file: URL) throws -> Int32 {
        try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true,
                                                attributes: [.posixPermissions: 0o700])
        let descriptor = open(file.path + ".lock", O_CREAT | O_RDWR | O_CLOEXEC, 0o600)
        guard descriptor >= 0 else { throw CocoaError(.fileWriteNoPermission) }
        let deadline = DispatchTime.now() + 0.1
        while flock(descriptor, LOCK_EX | LOCK_NB) != 0 {
            guard DispatchTime.now() < deadline else {
                close(descriptor)
                throw CocoaError(.fileLocking)
            }
            usleep(5_000)
        }
        return descriptor
    }

    static func unlock(_ descriptor: Int32) {
        _ = flock(descriptor, LOCK_UN)
        close(descriptor)
    }
}

/// The settings in use. Every change is saved shortly after it is made.
@MainActor
final class SettingsStore: ObservableObject {
    static let shared = SettingsStore()
    static let file = AppFolder.file("settings.json")

    enum Status: Equatable {
        case unchanged, saving, saved
        /// The original file could not be read at startup. Only a later successful read or explicit reset can replace it.
        case unreadable
        /// True if the user may not write the file.
        case failed(isDenied: Bool)
    }

    @Published private(set) var current: AppSettings
    @Published private(set) var status = Status.unchanged

    private let file: URL
    private var pending: DispatchWorkItem?
    /// What this process last read from the file or wrote to it. Only what differs from it was changed here.
    private var unchanged: AppSettings
    /// The file was there at the start but could not be read. It may be sound, so the defaults do not replace it:
    /// every save tries to read it first, and fails as long as that is not possible.
    var isUnread: Bool { status == .unreadable }
    /// The copy of a damaged file that this process has replaced.
    @Published private(set) var damaged: URL?

    init(file: URL = SettingsStore.file) {
        self.file = file
        var isUnread = false
        let loaded = Self.load(file, isUnread: &isUnread)
        current = loaded
        unchanged = loaded
        if isUnread { status = .unreadable }
    }

    /// A missing or damaged file gives the defaults. A file that cannot be read does too, but is reported.
    private static func load(_ file: URL, isUnread: inout Bool) -> AppSettings {
        do {
            return try AppSettings.read(Data(contentsOf: file)) ?? AppSettings().normalized
        } catch {
            isUnread = !AppFolder.isMissing(error)
            return AppSettings().normalized
        }
    }

    func change(_ body: (inout AppSettings) -> Void) {
        var changed = current
        body(&changed)
        changed = changed.normalized
        guard changed != current else { return }
        current = changed
        // A failure stays on show until the changes are saved.
        switch status {
        case .unreadable, .failed: break
        default: status = .saving
        }
        save(after: 0.4)
    }

    private func save(after delay: TimeInterval) {
        pending?.cancel()
        let work = DispatchWorkItem { [weak self] in _ = self?.save() }
        pending = work
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: work)
    }

    /// Also called at quit, so a change made just before is not lost. Another Sutty may share the file:
    /// only the values changed here are written, and the rest is kept as that one saved it.
    @discardableResult
    func save() -> Bool { save(replacesUnread: false) }

    private func save(replacesUnread: Bool) -> Bool {
        pending?.cancel()
        pending = nil
        var stillUnread = isUnread
        do {
            let lock = try AppFolder.lock(file)
            defer { AppFolder.unlock(lock) }
            let merged = try replacesUnread ? current : keepingOtherChanges()
            if !replacesUnread { stillUnread = false }
            try AppFolder.write(AppSettings.encoder.encode(merged), to: file)
            unchanged = merged
            if merged != current { current = merged }
            status = .saved
            return true
        } catch {
            let codes: [CocoaError.Code] = [.fileWriteNoPermission, .fileReadNoPermission]
            let code = (error as? CocoaError)?.code
            status = stillUnread ? .unreadable : .failed(isDenied: code.map { codes.contains($0) } ?? false)
            // The changes stay here until the other Sutty lets go of the file.
            if code == .fileLocking { save(after: 2) }
            return false
        }
    }

    /// The settings to write: those in the file, with every value that was changed here since it was last read.
    /// This also takes in a file that could not be read at the start, once it can be.
    private func keepingOtherChanges() throws -> AppSettings {
        let data: Data
        do { data = try Data(contentsOf: file) } catch {
            // A file that is there but cannot be read fails this save and stays as it is.
            if AppFolder.isMissing(error) { return current }
            throw error
        }
        guard let saved = AppSettings.read(data) else {
            // It makes no sense, but the user may still get something out of it. Without a copy it is not written over.
            let copy = file.path + ".damaged"
            if (try? Data(contentsOf: URL(fileURLWithPath: copy))) != data {
                let place = FileManager.default.fileExists(atPath: copy) ? "\(copy)-\(Int(Date.now.timeIntervalSince1970))" : copy
                try AppFolder.write(data, to: URL(fileURLWithPath: place))
                damaged = URL(fileURLWithPath: place)
            }
            return current
        }
        guard saved != unchanged,
              let mine = Self.values(current), let before = Self.values(unchanged), var merged = Self.values(saved) else { return current }
        for (name, value) in mine where !value.isEqual(before[name]) { merged[name] = value }
        guard let data = try? JSONSerialization.data(withJSONObject: merged), let settings = AppSettings.read(data) else { return current }
        return settings
    }

    private static func values(_ settings: AppSettings) -> [String: NSObject]? {
        guard let data = try? AppSettings.encoder.encode(settings) else { return nil }
        return (try? JSONSerialization.jsonObject(with: data)) as? [String: NSObject]
    }

    /// Back to the defaults, also over a file that could not be read. If they cannot be written, the current settings stay.
    func reset() -> Bool {
        let previous = current
        current = AppSettings().normalized
        guard save(replacesUnread: true) else {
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
