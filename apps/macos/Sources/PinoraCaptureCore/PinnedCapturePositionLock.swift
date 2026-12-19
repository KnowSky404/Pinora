/// Per-pin movement policy. Unlocking restores only the initial window capabilities.
package struct PinnedCapturePositionLock {
    private let initiallyMovable: Bool
    private let initiallyResizable: Bool
    package private(set) var isLocked = false
    private var isClosed = false

    package init(movable: Bool, resizable: Bool) {
        initiallyMovable = movable
        initiallyResizable = resizable
    }

    package var canMove: Bool { !isClosed && !isLocked && initiallyMovable }
    package var canResize: Bool { !isClosed && !isLocked && initiallyResizable }

    @discardableResult
    package mutating func toggle() -> Bool {
        guard !isClosed else { return false }
        isLocked.toggle()
        return true
    }

    package mutating func close() { isClosed = true }
}
