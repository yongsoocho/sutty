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

    /// Waits until no other Sutty reads and replaces this file. The lock is a file beside it, because
    /// replacing the file itself would release a lock on it. Give the result to `unlock`.
    static func lock(_ file: URL) throws -> Int32 {
        try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true,
                                                attributes: [.posixPermissions: 0o700])
        let descriptor = open(file.path + ".lock", O_CREAT | O_RDWR | O_CLOEXEC, 0o600)
        guard descriptor >= 0 else { throw CocoaError(.fileWriteNoPermission) }
        while flock(descriptor, LOCK_EX) != 0 {
            guard errno == EINTR else {
                close(descriptor)
                throw CocoaError(.fileWriteUnknown)
            }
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
        /// True if the user may not write the file.
        case failed(isDenied: Bool)
    }

    @Published private(set) var current: AppSettings
    @Published private(set) var status = Status.unchanged

    private let file: URL
    private var pending: DispatchWorkItem?
    /// What this process last read from the file or wrote to it. Only what differs from it was changed here.
    private var unchanged: AppSettings
    /// The file was there at the start but could not be read. It may be sound, so the defaults do not replace it.
    private(set) var isUnread = false

    init(file: URL = SettingsStore.file) {
        self.file = file
        var isUnread = false
        let loaded = Self.load(file, isUnread: &isUnread)
        current = loaded
        unchanged = loaded
        self.isUnread = isUnread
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
        pending?.cancel()
        let work = DispatchWorkItem { [weak self] in _ = self?.save() }
        pending = work
        status = .saving
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.4, execute: work)
    }

    /// Also called at quit, so a change made just before is not lost. Another Sutty may share the file:
    /// only the values changed here are written, and the rest is kept as that one saved it.
    @discardableResult
    func save() -> Bool { save(replacesUnread: false) }

    private func save(replacesUnread: Bool) -> Bool {
        pending?.cancel()
        pending = nil
        do {
            if isUnread, !replacesUnread { throw CocoaError(.fileReadNoPermission) }
            let lock = try AppFolder.lock(file)
            defer { AppFolder.unlock(lock) }
            let merged = try replacesUnread ? current : keepingOtherChanges()
            try AppFolder.write(AppSettings.encoder.encode(merged), to: file)
            isUnread = false
            unchanged = merged
            if merged != current { current = merged }
            status = .saved
            return true
        } catch {
            let codes: [CocoaError.Code] = [.fileWriteNoPermission, .fileReadNoPermission]
            status = .failed(isDenied: (error as? CocoaError).map { codes.contains($0.code) } ?? false)
            return false
        }
    }

    /// The settings to write: those in the file, with every value that was changed here since it was last read.
    private func keepingOtherChanges() throws -> AppSettings {
        let data: Data
        do { data = try Data(contentsOf: file) } catch {
            // A file that is there but cannot be read fails this save and stays as it is.
            if AppFolder.isMissing(error) { return current }
            throw error
        }
        // A damaged file holds nothing to keep.
        guard let saved = AppSettings.read(data), saved != unchanged,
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
