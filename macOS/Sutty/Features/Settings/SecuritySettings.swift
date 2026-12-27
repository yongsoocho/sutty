import SwiftUI

struct SecuritySettings: View {
    @State private var isOpen = false
    var body: some View {
        Expander(T("고급 · Known Hosts 관리", "Advanced · Known Hosts management"), isOpen: $isOpen) { KnownHostsView().padding(.top, 10) }
    }
}

/// The host keys the user trusts, and what changed in that list.
struct KnownHostsView: View {
    var store = KnownHosts.shared
    @State private var hosts: [KnownHosts.Entry] = []
    @State private var activity: [KnownHosts.Activity] = []
    @State private var isBroken = false
    @State private var isBusy = false
    @State private var status: (text: String, role: Palette.Role)?
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                VStack(alignment: .leading, spacing: 3) {
                    Title(T("보안 / Known Hosts", "Security / Known Hosts"), size: 15)
                    Note(T("SSH 서버의 공개 키 신뢰 기록을 확인하고 관리합니다.", "Inspect and manage trusted public keys for SSH servers."), size: 10.5)
                }
                Spacer()
                Button(T("새로고침", "Refresh")) { Task { if await reload() { show("Known Hosts를 새로고침했습니다.", "Known Hosts refreshed.", .statusGreen) } } }
                    .buttonStyle(.sutty(.standard)).help(T("저장된 Host key와 최근 활동을 다시 읽습니다.", "Reload saved host keys and recent activity."))
                    .accessibilityLabel(T("Known Hosts 목록 새로고침", "Refresh the Known Hosts list"))
            }
            Note(T("Host key를 삭제하면 다음 연결에서 다시 확인해야 합니다. 변경된 key는 이 화면에서 자동 교체되지 않습니다.",
                   "Deleting a host key requires verification again on the next connection. Changed keys are never replaced automatically here."), size: 10.5)
                .padding(10).frame(maxWidth: .infinity, alignment: .leading).background(palette[.pillBg], in: RoundedRectangle(cornerRadius: 7))
                .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.statusAmber]))
            if isBroken {
                VStack(alignment: .leading, spacing: 6) {
                    Text(verbatim: T("Known Hosts를 읽을 수 없습니다", "Known Hosts could not be loaded")).font(.system(size: 13, weight: .semibold)).foregroundStyle(palette[.statusRed])
                    Note(T("Known Hosts 파일이 손상되었거나 사용할 수 없습니다. 파일 권한을 확인한 뒤 다시 시도하세요. 안전을 위해 저장된 key를 추측하거나 자동 복구하지 않았습니다.",
                           "The Known Hosts file is corrupt or unavailable. Check file permissions and try again. Saved keys were not guessed or repaired automatically."), size: 10.5)
                }
                .card(radius: 8).overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.statusRed]))
            } else {
                trusted
                changes
            }
            if let status { Note(status.text, status.role, size: 10.5).frame(maxWidth: .infinity) }
        }
        .task { await reload() }
        .onReceive(NotificationCenter.default.publisher(for: KnownHosts.changed)) { _ in Task { await reload() } }
    }

    private func heading(_ text: String, _ count: Int, _ name: String) -> some View {
        HStack {
            FormLabel(text)
            Spacer()
            Text(verbatim: count.formatted()).font(.system(size: 10)).foregroundStyle(palette[.textFaint]).accessibilityLabel("\(name) \(count)")
        }
    }

    private var trusted: some View {
        VStack(alignment: .leading, spacing: 7) {
            heading(T("신뢰한 HOST KEY", "TRUSTED HOST KEYS"), hosts.count, T("신뢰한 Host key 수", "Trusted host key count"))
            if hosts.isEmpty {
                VStack(spacing: 6) {
                    Image(systemName: "lock").font(.system(size: 23)).foregroundStyle(palette[.textFaint]).accessibilityHidden(true)
                    Note(T("저장된 Host key가 없습니다.", "No host keys are saved."))
                    Note(T("처음 연결할 때 “신뢰하고 저장”을 선택하면 여기에 표시됩니다.", "Choose “Trust and save” on first connection to add one here."), .textFaint, size: 10)
                }
                .frame(maxWidth: .infinity).padding(6).card(radius: 8)
            } else {
                ShortScroll(maximum: 310) {
                    LazyVStack(spacing: 7) { ForEach(hosts) { row($0) } }
                }
                .accessibilityLabel(T("신뢰한 SSH Host key 목록", "Trusted SSH host key list"))
            }
        }
    }

    private func row(_ entry: KnownHosts.Entry) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 7) {
                Title(entry.endpoint.host, size: 12)
                Text(verbatim: "PORT \(entry.endpoint.port)").font(.system(size: 9.5)).foregroundStyle(palette[.textMuted])
                    .padding(.horizontal, 6).padding(.vertical, 2).background(palette[.pillBg], in: Capsule())
                Spacer()
                Button(T("삭제", "Delete")) { Task { await remove(entry) } }.buttonStyle(.sutty(.standard, height: 26)).disabled(isBusy)
                    .named(T("\(entry.endpoint) Host key 신뢰 삭제", "Remove trust for host key \(entry.endpoint)"))
            }
            VStack(alignment: .leading, spacing: 3) {
                Text(verbatim: entry.key.type).foregroundStyle(palette[.accentViolet])
                Text(verbatim: entry.key.fingerprint).foregroundStyle(palette[.accentTeal]).textSelection(.enabled)
            }
            .font(.system(size: 10, design: .monospaced))
            HStack(alignment: .top, spacing: 12) {
                date(T("최초 신뢰", "FIRST TRUSTED"), entry.added)
                date(T("마지막 사용", "LAST USED"), entry.lastUsed ?? entry.added)
            }
        }
        .card(padding: 10, radius: 8)
    }

    private func date(_ title: String, _ date: Date) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(verbatim: title).font(.system(size: 9)).foregroundStyle(palette[.textFaint])
            Text(verbatim: LogTime.minutes.string(from: date)).font(.system(size: 9.5)).foregroundStyle(palette[.textMuted])
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private var changes: some View {
        VStack(alignment: .leading, spacing: 7) {
            heading(T("로컬 보안 활동", "LOCAL SECURITY ACTIVITY"), activity.count, T("표시한 보안 활동 수", "Displayed security activity count"))
            if activity.isEmpty {
                Note(T("기록된 신뢰·회전·삭제 활동이 없습니다.", "No trust, rotation, or removal activity is recorded."), size: 10.5).frame(maxWidth: .infinity).card(padding: 14, radius: 8)
            } else {
                ShortScroll(maximum: 230) {
                    LazyVStack(spacing: 6) { ForEach(activity) { row($0) } }
                }
                .accessibilityLabel(T("Known Hosts 보안 활동 목록", "Known Hosts security activity list"))
            }
        }
    }

    private func row(_ item: KnownHosts.Activity) -> some View {
        let (title, keys) = switch item.kind {
        case .trusted: (T("신뢰 추가", "TRUSTED"), (item.current ?? "").replacingOccurrences(of: " ", with: "\n"))
        case .rotated: (T("Key 회전", "ROTATED"), T("기존: \(item.previous ?? "")\n새 key: \(item.current ?? "")", "Previous: \(item.previous ?? "")\nNew: \(item.current ?? "")"))
        case .removed: (T("신뢰 삭제", "REMOVED"), T("삭제됨: \(item.previous ?? "")", "Removed: \(item.previous ?? "")"))
        }
        let reason = switch item.reason {
        case "Initial explicit trust": T("사용자가 처음 신뢰함", "Initial explicit trust")
        case "User removed trust": T("사용자가 신뢰를 삭제함", "User removed trust")
        default: item.reason
        }
        return VStack(alignment: .leading, spacing: 5) {
            HStack {
                Text(verbatim: title).font(.system(size: 10.5, weight: .semibold)).foregroundStyle(palette[.accentTeal])
                Spacer()
                Text(verbatim: LogTime.seconds.string(from: item.date)).font(.system(size: 9)).foregroundStyle(palette[.textFaint])
            }
            Text(verbatim: item.endpoint.description).font(.system(size: 9.5, design: .monospaced)).foregroundStyle(palette[.textMuted])
            Text(verbatim: keys).font(.system(size: 9.5, design: .monospaced)).foregroundStyle(palette[.textPrimary]).textSelection(.enabled)
            if !reason.isEmpty { Note(reason, size: 10) }
        }
        .card(padding: 9, radius: 7)
    }

    private func show(_ korean: String, _ english: String, _ role: Palette.Role) { status = (T(korean, english), role) }

    @discardableResult
    private func reload() async -> Bool {
        do {
            let (hosts, activity) = try await Task.detached { [store] in (try store.entries(), try store.activity()) }.value
            self.hosts = hosts.sorted { ($0.endpoint.host, $0.endpoint.port) < ($1.endpoint.host, $1.endpoint.port) }
            self.activity = Array(activity.sorted { $0.date > $1.date }.prefix(100))
            isBroken = false
            return true
        } catch {
            isBroken = true
            show("Known Hosts를 읽지 못했습니다.", "Known Hosts could not be loaded.", .statusRed)
            return false
        }
    }

    private func remove(_ entry: KnownHosts.Entry) async {
        guard await DialogCenter.shared.ask(T("Known Host 삭제", "Delete Known Host"), primary: T("신뢰 삭제", "Remove trust"), content: {
            VStack(alignment: .leading, spacing: 8) {
                DialogText(T("이 Host key의 신뢰를 삭제하시겠습니까? 다음 연결에서는 서버 key를 다시 직접 확인해야 합니다.",
                             "Remove trust for this host key? You must verify the server key again on the next connection."))
                MonoText(entry.endpoint.description)
                MonoText("\(entry.key.type)\n\(entry.key.fingerprint)")
            }
        }) == .primary else { return }
        isBusy = true
        defer { isBusy = false }
        do {
            let isRemoved = try await Task.detached { [store] in try store.remove(entry.endpoint, expecting: entry.key) }.value
            await reload()
            if isRemoved { show("선택한 Host key의 신뢰를 삭제했습니다.", "Trust for the selected host key was removed.", .statusGreen) }
            else { show("선택한 Host key는 이미 삭제되었습니다.", "The selected host key had already been removed.", .statusAmber) }
        } catch is KnownHosts.KeyChanged {
            await reload()
            show("표시된 뒤 Host key 기록이 변경되어 삭제하지 않았습니다. 새 목록을 확인한 뒤 다시 시도하세요.",
                 "The host key record changed after it was displayed, so it was not removed. Review the refreshed list and try again.", .statusAmber)
        } catch {
            show("Host key를 삭제하지 못했습니다. 파일 권한을 확인하고 다시 시도하세요.",
                 "The host key could not be removed. Check file permissions and try again.", .statusRed)
        }
    }
}

/// As tall as its content, up to a limit.
struct ShortScroll<Content: View>: View {
    let maximum: CGFloat
    @ViewBuilder let content: Content

    var body: some View {
        ViewThatFits(in: .vertical) {
            content
            ScrollView { content }
        }
        .frame(maxHeight: maximum, alignment: .top).fixedSize(horizontal: false, vertical: true)
    }
}

enum LogTime {
    private static func formatter(_ format: String) -> DateFormatter {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.dateFormat = format
        return formatter
    }

    static let day = formatter("yyyy-MM-dd")
    static let minutes = formatter("yyyy-MM-dd HH:mm")
    static let seconds = formatter("yyyy-MM-dd HH:mm:ss")
    static let milliseconds = formatter("yyyy-MM-dd HH:mm:ss.SSS")
    static let file = formatter("yyyyMMdd-HHmmss")
}
