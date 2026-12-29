import SwiftUI

/// A value that a question changes and the asker reads afterwards.
@MainActor
final class Box<Value>: ObservableObject {
    @Published var value: Value {
        // The buttons of the question can depend on it.
        didSet { DialogCenter.shared.objectWillChange.send() }
    }
    init(_ value: Value) { self.value = value }
}

struct BoxField: View {
    @ObservedObject var box: Box<String>
    let label: String
    var placeholder = ""
    var isSecret = false
    var isMonospaced = false
    var focuses = true
    @FocusState private var isFocused: Bool

    var body: some View {
        Labeled(label) {
            Field(placeholder, text: $box.value, isSecret: isSecret, isMonospaced: isMonospaced) { DialogCenter.shared.submit() }
                .focused($isFocused).accessibilityLabel(label)
        }
        .onAppear { if focuses { DispatchQueue.main.async { isFocused = true } } }
    }
}

struct BoxCheck: View {
    @ObservedObject var box: Box<Bool>
    let label: String
    var body: some View { Check(label, isOn: $box.value) }
}

struct BoxChoice<Value: Hashable>: View {
    @ObservedObject var box: Box<Value>
    let options: [(value: Value, title: String)]
    var label = ""
    var body: some View {
        if label.isEmpty { Choice(selection: $box.value, options: options) } else {
            Labeled(label) { Choice(selection: $box.value, options: options, label: label) }
        }
    }
}

/// Rows of which one can be chosen.
struct ChoiceList: View {
    let rows: [(id: String, text: String)]
    @ObservedObject var choice: Box<String?>
    var height: CGFloat = 256
    /// After a double click.
    var submit: () -> Void = {}
    @Environment(\.palette) private var palette

    var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 1) {
                ForEach(rows, id: \.id) { row in
                    Text(verbatim: row.text).font(.system(size: 12, design: .monospaced)).foregroundStyle(palette[.textPrimary])
                        .lineLimit(1).truncationMode(.middle)
                        .padding(.horizontal, 8).padding(.vertical, 5).frame(maxWidth: .infinity, alignment: .leading)
                        .background(choice.value == row.id ? palette[.selectionBg] : .clear, in: RoundedRectangle(cornerRadius: 5))
                        .contentShape(Rectangle())
                        .onTapGesture(count: 2) {
                            choice.value = row.id
                            submit()
                        }
                        .simultaneousGesture(TapGesture().onEnded { choice.value = row.id })
                        .accessibilityAddTraits(choice.value == row.id ? [.isButton, .isSelected] : .isButton)
                        .accessibilityAction { choice.value = row.id }
                }
            }
            .padding(4)
        }
        .frame(height: min(height, CGFloat(rows.count) * 27 + 12))
        .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 7))
        .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.inputBorder]))
    }
}

struct PathPreview: View {
    let paths: String
    var height: CGFloat = 180
    @Environment(\.palette) private var palette
    var body: some View {
        ScrollView {
            Text(verbatim: paths).font(.system(size: 10.5, design: .monospaced)).foregroundStyle(palette[.textPrimary]).textSelection(.enabled)
                .frame(maxWidth: .infinity, alignment: .leading).padding(8)
        }
        .frame(maxHeight: height).fixedSize(horizontal: false, vertical: true)
        .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 7))
    }
}

struct ConflictChoice: View {
    let choice: Box<ConflictPolicy>
    let appliesToRest: Box<Bool>
    let message: String
    let isFolder: Bool

    var body: some View {
        DialogText(message)
        BoxChoice(box: choice, options: [
            (.skip, isFolder ? T("이 폴더 건너뛰기", "Skip this folder") : T("건너뛰기", "Skip")),
            (.overwrite, isFolder ? T("기존 폴더에 합쳐 덮어쓰기", "Merge into the folder and overwrite") : T("덮어쓰기", "Overwrite")),
            (.rename, T("새 이름으로 저장", "Keep both with a new name")),
        ])
        BoxCheck(box: appliesToRest, label: T("이 전송 작업의 나머지 충돌에도 적용", "Apply to the other conflicts of this transfer"))
    }
}

struct ComparisonList: View {
    let paths: String
    let rows: [FolderComparison]
    let choice: Box<String?>
    @State private var onlyDifferent = true

    var body: some View {
        let shown = onlyDifferent ? rows.filter(\.isDifferent) : rows
        DialogText(paths)
        Note(T("현재 표시된 이름·크기·수정 시각(초)을 비교합니다. 하위 폴더와 파일 내용은 검사하지 않습니다.",
               "Compares visible names, sizes and modification times to the second. Folder contents and file contents are not checked."), size: 12)
        Check(T("차이와 미확인 항목만", "Differences and unverified items only"), isOn: Binding(get: { onlyDifferent }, set: {
            onlyDifferent = $0
            choice.value = nil
        }))
        Note(T("표시 \(shown.count.formatted()) / 전체 \(rows.count.formatted())", "Showing \(shown.count.formatted()) of \(rows.count.formatted())"))
        ChoiceList(rows: shown.map { ($0.name, "\($0.match.title)  ·  \($0.name)") }, choice: choice)
    }
}
