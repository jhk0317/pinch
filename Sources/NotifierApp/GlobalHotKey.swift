import Carbon.HIToolbox
import NotifierCore

/// A system-wide shortcut via Carbon's RegisterEventHotKey: no Accessibility permission needed.
@MainActor
final class GlobalHotKey {
    var onPress: (() -> Void)?
    private var hotKeyRef: EventHotKeyRef?
    private var handlerRef: EventHandlerRef?
    private static let signature: OSType = 0x50494E43   // 'PINC'

    init() {
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        let context = Unmanaged.passUnretained(self).toOpaque()
        InstallEventHandler(GetApplicationEventTarget(), { _, _, context in
            guard let context else { return noErr }
            let hotKey = Unmanaged<GlobalHotKey>.fromOpaque(context).takeUnretainedValue()
            MainActor.assumeIsolated { hotKey.onPress?() }
            return noErr
        }, 1, &spec, context, &handlerRef)
    }

    /// Returns false when macOS refused it (another app owns the combination).
    @discardableResult
    func register(_ choice: HotKeyChoice) -> Bool {
        unregister()
        guard let keyCode = choice.keyCode else { return true }
        let id = EventHotKeyID(signature: Self.signature, id: 1)
        return RegisterEventHotKey(keyCode, choice.modifiers, id, GetApplicationEventTarget(), 0, &hotKeyRef) == noErr
    }

    func unregister() {
        if let hotKeyRef { UnregisterEventHotKey(hotKeyRef) }
        hotKeyRef = nil
    }
}
