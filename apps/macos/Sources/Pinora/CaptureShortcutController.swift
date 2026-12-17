import AppKit
import Carbon
import PinoraCaptureCore

@MainActor
final class CaptureShortcutController {
    private static let signature: OSType = 0x504E5241 // PNRA
    private let state = CaptureShortcutState()
    private let onCapture: () -> Void
    private var handler: EventHandlerRef?
    private var registrations: [UInt32: EventHotKeyRef] = [:]

    init(onCapture: @escaping () -> Void) {
        self.onCapture = onCapture
    }

    var selected: CaptureShortcut? { state.selected }
    var hasPendingCleanup: Bool { state.hasPendingCleanup }

    func configure(_ choice: CaptureShortcut?) -> ShortcutRegistration {
        let outcome = state.configure(choice, register: register, unregister: unregister)
        removeUnusedHandler()
        return outcome
    }

    func retryCleanup() {
        state.retryCleanup(unregister: unregister)
        removeUnusedHandler()
    }

    func stop() {
        _ = configure(nil)
        retryCleanup()
    }

    private func register(_ choice: CaptureShortcut, id: UInt32) -> ShortcutRegistration {
        guard installHandler() else { return .unavailable }
        let keyCode: Int
        switch choice {
        case .controlCommand6: keyCode = kVK_ANSI_6
        case .controlCommand7: keyCode = kVK_ANSI_7
        case .controlCommand8: keyCode = kVK_ANSI_8
        }

        var reference: EventHotKeyRef?
        let status = RegisterEventHotKey(UInt32(keyCode), UInt32(controlKey | cmdKey),
                                         EventHotKeyID(signature: Self.signature, id: id),
                                         GetApplicationEventTarget(), OptionBits(kEventHotKeyExclusive), &reference)
        if status == eventHotKeyExistsErr { return .conflict }
        guard status == noErr, let reference else { return .unavailable }
        registrations[id] = reference
        return .registered
    }

    private func unregister(_ id: UInt32) -> Bool {
        guard let reference = registrations[id] else { return true }
        guard UnregisterEventHotKey(reference) == noErr else { return false }
        registrations[id] = nil
        return true
    }

    private func removeUnusedHandler() {
        guard registrations.isEmpty, let handler else { return }
        if RemoveEventHandler(handler) == noErr { self.handler = nil }
    }

    private func installHandler() -> Bool {
        if handler != nil { return true }
        let events = [
            EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed)),
            EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyReleased))
        ]
        let callback: EventHandlerUPP = { _, event, context in
            guard Thread.isMainThread, let event, let context else { return OSStatus(eventNotHandledErr) }
            let kind = GetEventKind(event)
            guard kind == UInt32(kEventHotKeyPressed) || kind == UInt32(kEventHotKeyReleased) else {
                return OSStatus(eventNotHandledErr)
            }
            var id = EventHotKeyID()
            let result = GetEventParameter(event, EventParamName(kEventParamDirectObject),
                                           EventParamType(typeEventHotKeyID), nil, MemoryLayout<EventHotKeyID>.size,
                                           nil, &id)
            guard result == noErr else { return OSStatus(eventNotHandledErr) }
            let controller = Unmanaged<CaptureShortcutController>.fromOpaque(context).takeUnretainedValue()
            return MainActor.assumeIsolated {
                guard id.signature == CaptureShortcutController.signature, controller.state.owns(id: id.id) else {
                    return OSStatus(eventNotHandledErr)
                }
                if controller.state.handle(id: id.id, pressed: kind == UInt32(kEventHotKeyPressed)) {
                    controller.onCapture()
                }
                return noErr
            }
        }
        let result = InstallEventHandler(GetApplicationEventTarget(), callback, events.count, events,
                                         Unmanaged.passUnretained(self).toOpaque(), &handler)
        return result == noErr && handler != nil
    }
}
