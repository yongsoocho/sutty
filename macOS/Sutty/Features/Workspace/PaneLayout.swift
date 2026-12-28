import CoreGraphics
import Foundation

enum SplitDirection: Equatable { case right, down }
enum FocusDirection { case left, right, up, down }

/// Which pane holds which tabs, and where each pane is. It has the rules of Sutty for Windows:
/// at most four columns and two rows, a new pane is empty and second, a pane that loses its
/// last tab folds, and joining undoes the newest split. It only places tabs and never opens,
/// closes or restarts what a tab holds.
struct PaneLayout {
    enum SplitCheck: Equatable { case allowed, tooManyColumns, tooManyRows, tooSmall }

    struct Pane: Equatable, Identifiable {
        let id: Int
        var tabs: [UUID] = []
        var selected: UUID?
    }

    struct Boundary: Equatable, Identifiable {
        let id: Int
        let direction: SplitDirection
        let bounds: CGRect
        /// The space both sides share.
        let area: CGRect
    }

    private indirect enum Node {
        case pane(Pane)
        case split(id: Int, direction: SplitDirection, first: Node, second: Node, ratio: CGFloat)
    }

    static let maximumColumns = 4
    static let maximumRows = 2
    static let smallest = CGSize(width: 240, height: 200)
    static let boundary: CGFloat = 6

    private var root = Node.pane(Pane(id: 1))
    private var nextID = 2
    private(set) var activePane = 1

    // MARK: - Reading

    /// From left to right and top to bottom.
    var panes: [Pane] { Self.panes(root) }
    var tabs: [UUID] { panes.flatMap(\.tabs) }
    var active: Pane { pane(activePane)! }
    func pane(_ id: Int) -> Pane? { panes.first { $0.id == id } }
    func pane(of tab: UUID) -> Pane? { panes.first { $0.tabs.contains(tab) } }

    private static func panes(_ node: Node) -> [Pane] {
        switch node {
        case .pane(let pane): [pane]
        case .split(_, _, let first, let second, _): panes(first) + panes(second)
        }
    }

    // MARK: - Tabs

    mutating func add(_ tab: UUID) {
        change(activePane) {
            $0.tabs.append(tab)
            $0.selected = tab
        }
    }

    mutating func select(_ tab: UUID) {
        guard let owner = pane(of: tab) else { return }
        change(owner.id) { $0.selected = tab }
        activePane = owner.id
    }

    mutating func activate(_ id: Int) {
        if pane(id) != nil { activePane = id }
    }

    /// Puts a tab before the one that is now at `index` of a pane, and activates it there.
    mutating func move(_ tab: UUID, to target: Int, at index: Int? = nil) {
        guard let source = pane(of: tab), let destination = pane(target) else { return }
        var place = index ?? destination.tabs.count
        if source.id == target, let old = source.tabs.firstIndex(of: tab), old < place { place -= 1 }
        takeOut(tab, from: source.id)
        change(target) {
            $0.tabs.insert(tab, at: min(max(place, 0), $0.tabs.count))
            $0.selected = tab
        }
        activePane = target
        fold(source.id)
    }

    mutating func remove(_ tab: UUID) {
        guard let owner = pane(of: tab) else { return }
        takeOut(tab, from: owner.id)
        fold(owner.id)
    }

    /// Removes an empty pane, unless it is the only one.
    mutating func fold(_ id: Int) {
        guard let empty = pane(id), empty.tabs.isEmpty, panes.count > 1 else { return }
        var heir: Int?
        func without(_ node: Node) -> Node {
            guard case .split(let split, let direction, let first, let second, let ratio) = node else { return node }
            if case .pane(let pane) = first, pane.id == id {
                heir = Self.panes(second).first?.id
                return second
            }
            if case .pane(let pane) = second, pane.id == id {
                heir = Self.panes(first).first?.id
                return first
            }
            return .split(id: split, direction: direction, first: without(first), second: without(second), ratio: ratio)
        }
        root = without(root)
        if activePane == id, let heir { activePane = heir }
    }

    // The neighbour takes the selection, as in any tab strip.
    private mutating func takeOut(_ tab: UUID, from id: Int) {
        change(id) {
            guard let index = $0.tabs.firstIndex(of: tab) else { return }
            $0.tabs.remove(at: index)
            if $0.selected == tab { $0.selected = $0.tabs.isEmpty ? nil : $0.tabs[min(index, $0.tabs.count - 1)] }
        }
    }

    private mutating func change(_ id: Int, _ body: (inout Pane) -> Void) {
        func changed(_ node: Node) -> Node {
            switch node {
            case .pane(var pane):
                if pane.id == id { body(&pane) }
                return .pane(pane)
            case .split(let split, let direction, let first, let second, let ratio):
                return .split(id: split, direction: direction, first: changed(first), second: changed(second), ratio: ratio)
            }
        }
        root = changed(root)
    }

    // MARK: - Splits

    func check(_ direction: SplitDirection, in size: CGSize) -> SplitCheck {
        let grid = Self.grid(root, splitting: activePane, direction)
        if grid.columns > Self.maximumColumns { return .tooManyColumns }
        if grid.rows > Self.maximumRows { return .tooManyRows }
        let needed = Self.extent(grid)
        if size.width < needed.width || size.height < needed.height { return .tooSmall }
        let current = arrange(in: size).panes[activePane] ?? .zero
        let (extent, minimum) = direction == .right
            ? (current.width, Self.smallest.width) : (current.height, Self.smallest.height)
        return extent >= minimum * 2 + Self.boundary ? .allowed : .tooSmall
    }

    /// Halves the active pane, which stays active. The new pane is empty.
    @discardableResult
    mutating func split(_ direction: SplitDirection, in size: CGSize) -> SplitCheck {
        let result = check(direction, in: size)
        guard result == .allowed else { return result }
        let added = Pane(id: nextID)
        let split = nextID + 1
        nextID += 2
        let origin = activePane
        func divided(_ node: Node) -> Node {
            switch node {
            case .pane(let pane) where pane.id == origin:
                .split(id: split, direction: direction, first: node, second: .pane(added), ratio: 0.5)
            case .pane: node
            case .split(let id, let kind, let first, let second, let ratio):
                .split(id: id, direction: kind, first: divided(first), second: divided(second), ratio: ratio)
            }
        }
        root = divided(root)
        return result
    }

    /// Undoes the newest split. The tabs of the pane it added follow those of the pane it came from.
    mutating func mergeNewest() {
        // A split inside another one is always newer, so the newest has two plain panes.
        guard let newest = Self.splits(root).max() else { return }
        var merged: Int?
        func joined(_ node: Node) -> Node {
            guard case .split(let id, let direction, let first, let second, let ratio) = node else { return node }
            guard id == newest, case .pane(var origin) = first, case .pane(let added) = second else {
                return .split(id: id, direction: direction, first: joined(first), second: joined(second), ratio: ratio)
            }
            origin.tabs += added.tabs
            // The session in use stays selected.
            if (activePane == added.id && added.selected != nil) || origin.selected == nil { origin.selected = added.selected }
            if activePane == added.id { merged = origin.id }
            return .pane(origin)
        }
        root = joined(root)
        if let merged { activePane = merged }
    }

    private static func splits(_ node: Node) -> [Int] {
        guard case .split(let id, _, let first, let second, _) = node else { return [] }
        return [id] + splits(first) + splits(second)
    }

    /// Moves a boundary so that its first side gets `extent`.
    mutating func moveBoundary(_ id: Int, to extent: CGFloat, in size: CGSize) {
        guard let area = arrange(in: size).boundaries.first(where: { $0.id == id })?.area else { return }
        func moved(_ node: Node) -> Node {
            guard case .split(let split, let direction, let first, let second, let ratio) = node else { return node }
            guard split == id else {
                return .split(id: split, direction: direction, first: moved(first), second: moved(second), ratio: ratio)
            }
            let total = (direction == .right ? area.width : area.height) - Self.boundary
            let least = Self.minimum(first, direction)
            let most = total - Self.minimum(second, direction)
            guard total > 0, least <= most else { return node }
            return .split(id: split, direction: direction, first: first, second: second, ratio: min(max(extent, least), most) / total)
        }
        root = moved(root)
    }

    // MARK: - Places

    /// Smallest sizes win over the saved ratios while they fit. The ratios stay, so a window
    /// that grows back shows them again.
    func arrange(in size: CGSize) -> (panes: [Int: CGRect], boundaries: [Boundary]) {
        var panes: [Int: CGRect] = [:]
        var boundaries: [Boundary] = []
        func place(_ node: Node, _ area: CGRect) {
            guard case .split(let id, let direction, let first, let second, let ratio) = node else {
                if case .pane(let pane) = node { panes[pane.id] = area }
                return
            }
            let total = max(0, (direction == .right ? area.width : area.height) - Self.boundary)
            let least = Self.minimum(first, direction)
            let other = Self.minimum(second, direction)
            let extent = least + other <= total ? min(max(ratio * total, least), total - other) : total * least / (least + other)
            if direction == .right {
                place(first, CGRect(x: area.minX, y: area.minY, width: extent, height: area.height))
                boundaries.append(Boundary(id: id, direction: direction, bounds: CGRect(
                    x: area.minX + extent, y: area.minY, width: Self.boundary, height: area.height), area: area))
                place(second, CGRect(x: area.minX + extent + Self.boundary, y: area.minY, width: total - extent, height: area.height))
            } else {
                place(first, CGRect(x: area.minX, y: area.minY, width: area.width, height: extent))
                boundaries.append(Boundary(id: id, direction: direction, bounds: CGRect(
                    x: area.minX, y: area.minY + extent, width: area.width, height: Self.boundary), area: area))
                place(second, CGRect(x: area.minX, y: area.minY + extent + Self.boundary, width: area.width, height: total - extent))
            }
        }
        place(root, CGRect(origin: .zero, size: CGSize(width: max(0, size.width), height: max(0, size.height))))
        return (panes, boundaries)
    }

    /// The pane beside the active one: the nearest edge first, then the longest shared side.
    func neighbor(_ direction: FocusDirection, in size: CGSize) -> Int? {
        let places = arrange(in: size).panes
        guard let source = places[activePane] else { return nil }
        var best: (id: Int, gap: CGFloat, span: CGFloat)?
        for pane in panes where pane.id != activePane {
            guard let target = places[pane.id] else { continue }
            let gap = switch direction {
            case .left: source.minX - target.maxX
            case .right: target.minX - source.maxX
            case .up: source.minY - target.maxY
            case .down: target.minY - source.maxY
            }
            let span = [.left, .right].contains(direction)
                ? min(source.maxY, target.maxY) - max(source.minY, target.minY)
                : min(source.maxX, target.maxX) - max(source.minX, target.minX)
            guard gap >= 0, span > 0 else { continue }
            if let best, gap > best.gap || (gap == best.gap && span <= best.span) { continue }
            best = (pane.id, gap, span)
        }
        return best?.id
    }

    /// How many columns and rows a part takes, with one pane counted as already split.
    private static func grid(
        _ node: Node, splitting target: Int? = nil, _ direction: SplitDirection = .right
    ) -> (columns: Int, rows: Int) {
        switch node {
        case .pane(let pane):
            guard pane.id == target else { return (1, 1) }
            return direction == .right ? (2, 1) : (1, 2)
        case .split(_, let kind, let first, let second, _):
            let one = grid(first, splitting: target, direction)
            let two = grid(second, splitting: target, direction)
            return kind == .right
                ? (one.columns + two.columns, max(one.rows, two.rows)) : (max(one.columns, two.columns), one.rows + two.rows)
        }
    }

    private static func extent(_ grid: (columns: Int, rows: Int)) -> CGSize {
        CGSize(width: CGFloat(grid.columns) * smallest.width + CGFloat(grid.columns - 1) * boundary,
               height: CGFloat(grid.rows) * smallest.height + CGFloat(grid.rows - 1) * boundary)
    }

    private static func minimum(_ node: Node, _ direction: SplitDirection) -> CGFloat {
        let size = extent(grid(node))
        return direction == .right ? size.width : size.height
    }
}
