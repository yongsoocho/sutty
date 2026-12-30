import SwiftUI

extension SettingsStore {
    func binding<Value>(_ path: WritableKeyPath<AppSettings, Value>) -> Binding<Value> {
        Binding(get: { self.current[keyPath: path] }, set: { value in self.change { $0[keyPath: path] = value } })
    }
}

/// A switch under its title, with words for what it does now.
struct SettingSwitch: View {
    let title: String
    let path: WritableKeyPath<AppSettings, Bool>
    let on: String?
    let off: String?
    let tip: String
    @ObservedObject private var settings = SettingsStore.shared
    @Environment(\.palette) private var palette

    init(_ title: String, _ path: WritableKeyPath<AppSettings, Bool>, on: String? = nil, off: String? = nil, tip: String = "") {
        (self.title, self.path, self.on, self.off, self.tip) = (title, path, on, off, tip)
    }

    var body: some View {
        let isOn = settings.current[keyPath: path]
        VStack(alignment: .leading, spacing: 6) {
            Text(verbatim: title).font(.system(size: 13)).fixedSize(horizontal: false, vertical: true)
            HStack(spacing: 10) {
                Toggle(title, isOn: settings.binding(path)).labelsHidden().toggleStyle(.switch).controlSize(.small).tint(palette[.controlAccentFill])
                Text(verbatim: isOn ? on ?? T("켬", "On") : off ?? T("끔", "Off")).font(.system(size: 13)).fixedSize(horizontal: false, vertical: true).accessibilityHidden(true)
            }
        }
        .foregroundStyle(palette[.textPrimary]).help(tip)
    }
}

/// A number that counts once the user leaves the field or presses Return.
struct SettingNumber: View {
    let title: String
    let path: WritableKeyPath<AppSettings, Int>
    let range: ClosedRange<Int>
    /// Shows buttons that change the number by one.
    var hasStepper = false
    /// Zero means that Sutty chooses. The field is then empty and says so.
    var isAutomatic = false
    @ObservedObject private var settings = SettingsStore.shared
    @State private var text = ""
    @FocusState private var isFocused: Bool

    init(_ title: String, _ path: WritableKeyPath<AppSettings, Int>, _ range: ClosedRange<Int>, hasStepper: Bool = false, isAutomatic: Bool = false) {
        (self.title, self.path, self.range, self.hasStepper, self.isAutomatic) = (title, path, range, hasStepper, isAutomatic)
    }

    private var value: Int { settings.current[keyPath: path] }
    private var shown: String { isAutomatic && value <= 0 ? "" : String(value) }

    var body: some View {
        Labeled(title) {
            HStack(spacing: 6) {
                Field(isAutomatic ? T("자동", "Auto") : "", text: $text, onSubmit: commit).focused($isFocused).accessibilityLabel(title)
                    .onKeyPress(.upArrow) { step(1) }.onKeyPress(.downArrow) { step(-1) }
                if hasStepper { Stepper(title, value: settings.binding(path), in: range).labelsHidden() }
            }
        }
        .onAppear { text = shown }
        .onDisappear(perform: commit)
        .onChange(of: value) { text = shown }
        .onChange(of: isFocused) { if !$1 { commit() } }
    }

    private func commit() {
        // An empty field stays automatic, or goes back to the number it had.
        guard let number = Int(text.trimmed) else { return text = shown }
        let number2 = number.clamped(range.lowerBound, range.upperBound)
        settings.change { $0[keyPath: path] = number2 }
        text = shown
    }

    private func step(_ change: Int) -> KeyPress.Result {
        commit()
        // An automatic size has no number to count from.
        guard !isAutomatic || value > 0 else { return .handled }
        settings.change { $0[keyPath: path] = (value + change).clamped(range.lowerBound, range.upperBound) }
        return .handled
    }
}

/// Shows a shortcut and takes the next keys the user presses while it has the keyboard.
struct ShortcutField: View {
    let title: String
    let text: String
    let onPress: (NSEvent) -> Void
    let onClear: () -> Void
    @State private var isFocused = false
    @Environment(\.palette) private var palette

    var body: some View {
        Labeled(title) {
            HStack(spacing: 8) {
                Text(verbatim: text.isEmpty ? T("사용 안 함", "Off") : text)
                    .font(.system(size: 12.5)).foregroundStyle(palette[text.isEmpty ? .textPlaceholder : .textPrimary])
                    .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 10).frame(height: 34)
                    .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 7))
                    .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[isFocused ? .accentBlue : .inputBorder], lineWidth: isFocused ? 1.5 : 1))
                    .overlay { KeyCatcher(title: title, value: text, isFocused: $isFocused, onPress: onPress) }
                Button(T("해제", "Turn off"), action: onClear).buttonStyle(.sutty(.standard, height: 34)).accessibilityLabel("\(title) · " + T("해제", "Turn off"))
            }
        }
    }
}

private struct KeyCatcher: NSViewRepresentable {
    let title: String
    let value: String
    @Binding var isFocused: Bool
    let onPress: (NSEvent) -> Void

    final class Catcher: NSView {
        var onFocus: (Bool) -> Void = { _ in }
        var onPress: (NSEvent) -> Void = { _ in }
        private var monitor: Any?

        override var acceptsFirstResponder: Bool { true }
        override func mouseDown(with event: NSEvent) { window?.makeFirstResponder(self) }

        override func becomeFirstResponder() -> Bool {
            onFocus(true)
            // Menus would otherwise run the command that the keys have now.
            monitor = monitor ?? NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
                guard let self, event.window === window, window?.firstResponder === self else { return event }
                // Tab and Escape keep their use, so nobody is stuck here.
                guard event.modifierFlags.contains(.command) || ![48, 53].contains(event.keyCode) else { return event }
                if !event.isARepeat { onPress(event) }
                return nil
            }
            return true
        }

        override func resignFirstResponder() -> Bool {
            stop()
            onFocus(false)
            return true
        }

        override func viewWillMove(toWindow window: NSWindow?) { if window == nil { stop() } }

        private func stop() {
            if let monitor { NSEvent.removeMonitor(monitor) }
            monitor = nil
        }
    }

    func makeNSView(context: Context) -> Catcher {
        let view = Catcher()
        view.setAccessibilityElement(true)
        view.setAccessibilityRole(.textField)
        return view
    }

    func updateNSView(_ view: Catcher, context: Context) {
        view.onPress = onPress
        view.onFocus = { isFocused in DispatchQueue.main.async { self.isFocused = isFocused } }
        view.setAccessibilityLabel(title)
        view.setAccessibilityValue(value)
    }
}
