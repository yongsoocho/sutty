import CryptoKit
import Foundation

/// What a support bundle says about one connection. The title and the address are for the preview
/// on this Mac and never part of the file.
struct SupportTarget: Identifiable, Equatable {
    let id: String
    var label: String
    var title: String
    var endpoint: String
    var status: String
    /// "NONE" without an unsolved failure.
    var code: String
    var route: String
    var method: String
    var events: [ConnectionEvents.Event]
    var correlation: String { id }

    /// The last failure that no later success of the same step replaced.
    static func failure(in events: [ConnectionEvents.Event]) -> ConnectionEvents.Event? {
        let last = Dictionary(events.map { ($0.stage, $0) }) { $1 }.values.filter { event in
            if case .failed = event.status { return true }
            return event.status == .cancelled
        }
        return last.max { $0.sequence < $1.sequence }
    }
}

/// A ZIP file with two JSON files: a manifest and a report without names, addresses, paths or text.
enum SupportBundle {
    static let maximumEvents = 128

    private struct Manifest: Encodable {
        var schemaVersion = 1
        var format = "sutty-support-bundle"
        var files = ["manifest.json", "report.json"]
        let reportSizeBytes: Int
        let reportSha256: String
    }

    private struct Report: Encodable {
        struct Event: Encodable {
            let sequence: Int, timestampUtc: String, correlationId: String, stage: String, status: String, errorCode: String, elapsedMilliseconds: Int?
        }
        var schemaVersion = 1
        let appVersion: String, appBuild: String, macOSBuild: String, processArchitecture: String, routeType: String, authenticationType: String
        let stableErrorCode: String, correlationId: String
        var settingsSchemaVersion = 1
        let events: [Event]
    }

    /// The newest events, and in any case the last state of every step.
    static func selected(_ events: [ConnectionEvents.Event]) -> [ConnectionEvents.Event] {
        var chosen = Array(Dictionary(events.map { ($0.stage, $0) }) { $1 }.values)
        for event in events.reversed() where chosen.count < maximumEvents && !chosen.contains(event) { chosen.append(event) }
        return chosen.sorted { $0.sequence < $1.sequence }
    }

    static func data(_ target: SupportTarget) throws -> Data {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        let time = ISO8601DateFormatter()
        time.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        let report = try encoder.encode(Report(
            appVersion: AppInfo.version, appBuild: AppInfo.build.isEmpty ? "local" : AppInfo.build, macOSBuild: AppInfo.system, processArchitecture: AppInfo.architecture,
            routeType: target.route, authenticationType: target.method, stableErrorCode: target.code, correlationId: target.correlation,
            events: selected(target.events).map { event in
                let (status, code) = switch event.status {
                case .notStarted: ("NotStarted", "NONE")
                case .running: ("Running", "NONE")
                case .succeeded: ("Succeeded", "NONE")
                case .skipped: ("Skipped", "NONE")
                case .cancelled: ("Cancelled", "CONNECTION_CANCELLED")
                case .failed(let code): ("Failed", code)
                }
                return Report.Event(sequence: event.sequence, timestampUtc: time.string(from: event.date), correlationId: event.correlation,
                                    stage: event.stage.rawValue, status: status, errorCode: code, elapsedMilliseconds: event.milliseconds)
            }))
        let manifest = try encoder.encode(Manifest(reportSizeBytes: report.count, reportSha256: hash(report)))
        return ZipArchive.data([("manifest.json", manifest), ("report.json", report)])
    }

    static func hash(_ data: Data) -> String { SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined() }
}

/// Writes small ZIP files without compression.
enum ZipArchive {
    static func data(_ files: [(name: String, data: Data)]) -> Data {
        var archive = Data(), directory = Data()
        // Values and their lengths. With + or += Xcode 26.6 takes too long to compile this.
        func add(_ values: (Int, Int)..., to data: inout Data) {
            for (value, count) in values {
                for index in 0..<count { data.append(UInt8(truncatingIfNeeded: value >> (8 * index))) }
            }
        }
        for (name, data) in files {
            let name = Data(name.utf8), size = data.count, sum = Int(checksum(data))
            // Version 2.0, UTF-8 names, stored, 1980-01-01 so that the same report gives the same file.
            var common = Data()
            add((20, 2), (0x800, 2), (0, 2), (0, 2), (0x21, 2), (sum, 4), (size, 4), (size, 4), (name.count, 2), (0, 2), to: &common)
            add((0x0201_4B50, 4), (20, 2), to: &directory)
            directory.append(common)
            add((0, 2), (0, 2), (0, 2), (0, 4), (archive.count, 4), to: &directory)
            directory.append(name)
            add((0x0403_4B50, 4), to: &archive)
            archive.append(common)
            archive.append(name)
            archive.append(data)
        }
        let start = archive.count
        archive.append(directory)
        add((0x0605_4B50, 4), (0, 4), (files.count, 2), (files.count, 2), (directory.count, 4), (start, 4), (0, 2), to: &archive)
        return archive
    }

    /// CRC-32 as ZIP uses it.
    static func checksum(_ data: Data) -> UInt32 {
        ~data.reduce(~UInt32(0)) { value, byte in
            (0..<8).reduce(value ^ UInt32(byte)) { value, _ in value & 1 == 1 ? value >> 1 ^ 0xEDB8_8320 : value >> 1 }
        }
    }
}
