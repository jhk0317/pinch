import AppKit
import NotifierCore
import Observation
import SwiftUI

/// State and actions behind the settings and onboarding windows.
@MainActor
@Observable
final class SettingsViewModel {
    let preferences: PreferencesStore
    let health: HealthMonitor
    @ObservationIgnored let paths: AppPaths
    @ObservationIgnored weak var app: AppModel?
    var hooksInstalled = false
    var hookMessage: String?
    var loginEnabled = LoginItem.isEnabled
    /// Set when the login shell or launchd reports CLAUDE_CONFIG_DIR during onboarding.
    var detectedConfigPath: String?

    init(preferences: PreferencesStore, health: HealthMonitor, app: AppModel) {
        self.preferences = preferences
        self.health = health
        self.paths = app.paths
        self.app = app
        hooksInstalled = hooks.isInstalled
    }

    /// Always reflects the chosen settings file.
    var hooks: HookSetup { HookSetup(paths: paths, customSettingsPath: preferences.value.claudeSettingsPath) }

    func refreshHookState() {
        hooksInstalled = hooks.isInstalled
        app?.checkHealth()
    }

    /// Uses `$CLAUDE_CONFIG_DIR/settings.json` when the user has one and hasn't picked a file yet.
    func detectClaudeConfig() async {
        guard preferences.value.claudeSettingsPath == nil, let path = await ClaudeConfigLocator.detectSettingsPath() else { return }
        let standard = HookSetup(paths: paths).settingsURL.path
        guard path != standard else { return }
        detectedConfigPath = path
        preferences.update { $0.claudeSettingsPath = path }
        refreshHookState()
    }

    func chooseSettingsFile() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = true
        panel.canChooseDirectories = true
        panel.showsHiddenFiles = true
        panel.directoryURL = hooks.settingsURL.deletingLastPathComponent()
        panel.message = L10n.t("settings.hooks.choose.message")
        guard panel.runModal() == .OK, let url = panel.url else { return }
        var isDirectory: ObjCBool = false
        FileManager.default.fileExists(atPath: url.path, isDirectory: &isDirectory)
        let file = isDirectory.boolValue ? url.appendingPathComponent("settings.json") : url
        preferences.update { $0.claudeSettingsPath = file.path }
        refreshHookState()
    }

    func useDefaultSettingsFile() {
        preferences.update { $0.claudeSettingsPath = nil }
        refreshHookState()
    }

    func binding<T>(_ keyPath: WritableKeyPath<AppPreferences, T>) -> Binding<T> {
        Binding(get: { self.preferences.value[keyPath: keyPath] },
                set: { newValue in self.preferences.update { $0[keyPath: keyPath] = newValue } })
    }

    /// Installs the hooks; returns the backup path for display, or nil after showing an error.
    @discardableResult
    func installHooks() -> Bool {
        do {
            let backup = try hooks.install()
            hookMessage = backup.map { L10n.f("settings.hooks.backup", $0.path) }
            refreshHookState()
            health.runSelfTest(hooks)
            return true
        } catch {
            hookMessage = HookSetup.message(for: error)
            return false
        }
    }

    func removeHooks() {
        do {
            let backup = try hooks.uninstall()
            hookMessage = backup.map { L10n.f("settings.hooks.backup", $0.path) }
        } catch {
            hookMessage = HookSetup.message(for: error)
        }
        refreshHookState()
    }

    func setLogin(_ enabled: Bool) {
        do {
            try LoginItem.set(enabled)
        } catch {
            hookMessage = L10n.f("error.generic", error.localizedDescription)
        }
        loginEnabled = LoginItem.isEnabled
        preferences.update { $0.launchAtLogin = loginEnabled }
    }

    func preview(_ soundID: String, _ kind: AlertKind) {
        app?.overlay?.soundPlayer.preview(soundID: soundID, kind: kind, volume: preferences.value.volume)
    }

    func testAlert() {
        app?.injectTestAlert(name: L10n.t("onboarding.testSession"))
    }

    static let supportURL = URL(string: "https://buymeacoffee.com/jhk0317")!

    // MARK: usage (spec §5.11)

    var usageInstalled = false
    /// Pinch's status line runs one the user had (then the terminal toggle means "under it").
    var usageChained = false
    var usageMessage: String?

    func refreshUsageState() {
        usageInstalled = app?.usageInstalled ?? false
        usageChained = usageInstalled && (app?.statusLine.chainsAnother ?? false)
    }

    /// Turns Pinch's status line on or off; a failure is shown under the toggle.
    func setUsage(_ on: Bool) {
        usageMessage = on ? app?.turnOnUsage() : app?.turnOffUsage()
        refreshUsageState()
    }

    var statusLineFile: String {
        (hooks.settingsURL.path as NSString).abbreviatingWithTildeInPath
    }

    // MARK: updates (spec §5.10). Sparkle keeps these in its own defaults; they are copied here when
    // Settings opens because its update alert can change them too.

    var checksForUpdates = false
    var installsUpdates = false
    var lastUpdateCheck: Date?

    func refreshUpdateState() {
        guard let updater = app?.updater?.updater else { return }
        checksForUpdates = updater.automaticallyChecksForUpdates
        installsUpdates = updater.automaticallyDownloadsUpdates
        lastUpdateCheck = updater.lastUpdateCheckDate
    }

    func setChecksForUpdates(_ on: Bool) {
        app?.updater?.updater.automaticallyChecksForUpdates = on
        refreshUpdateState()
    }

    func setInstallsUpdates(_ on: Bool) {
        app?.updater?.updater.automaticallyDownloadsUpdates = on
        refreshUpdateState()
    }

    func checkForUpdates() {
        app?.updater?.checkForUpdates()
    }

    func openSkinFolder() {
        guard let folder = Bundle.main.resourceURL?.appendingPathComponent("Skins/clawd") else { return }
        NSWorkspace.shared.activateFileViewerSelecting([folder])
    }
}

/// "Last signal 2 min ago", or what's wrong with the hooks.
struct HealthLine: View {
    let health: HealthMonitor

    var body: some View {
        TimelineView(.periodic(from: .now, by: 30)) { context in
            switch health.hookHealth {
            case .ok:
                Text(health.lastEventAt.map { L10n.f("health.lastEvent", MenuBuilder.elapsed(since: $0, now: context.date)) } ?? L10n.t("health.noEventYet"))
                    .foregroundStyle(.secondary)
            case .notInstalled: Label(L10n.t("health.notInstalled"), systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
            case .disabled: Label(L10n.t("health.disabled"), systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
            case .unreadable: Label(L10n.t("health.unreadable"), systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
            }
        }
    }
}

/// Ten sounds with previews; the selected one is marked (spec §5.6).
struct SoundPicker: View {
    @Bindable var model: SettingsViewModel

    var body: some View {
        VStack(spacing: 2) {
            ForEach(SoundCatalog.all, id: \.id) { option in
                HStack {
                    Image(systemName: model.preferences.value.soundID == option.id ? "largecircle.fill.circle" : "circle")
                        .foregroundStyle(Color.accentColor)
                    Text(L10n.t(option.nameKey))
                    Spacer()
                    Button(L10n.t("settings.preview.done")) { model.preview(option.id, .done) }
                    Button(L10n.t("settings.preview.wait")) { model.preview(option.id, .waiting) }
                }
                .contentShape(Rectangle())
                .onTapGesture { model.preferences.update { $0.soundID = option.id } }
                .padding(.vertical, 2)
            }
        }
        .buttonStyle(.borderless)
    }
}

/// Mute only / don't jump only / both, for screen sharing (spec addition, 2026-11-29).
struct SharingModePicker: View {
    @Bindable var model: SettingsViewModel

    var body: some View {
        Picker(L10n.t("settings.sharing.mode"), selection: model.binding(\.sharingQuietMode)) {
            Text(L10n.t("sharing.mode.both")).tag(SharingQuietMode.both)
            Text(L10n.t("sharing.mode.muteSound")).tag(SharingQuietMode.muteSound)
            Text(L10n.t("sharing.mode.noJump")).tag(SharingQuietMode.noJump)
        }
        .pickerStyle(.radioGroup)
    }
}

/// One settings tab: a grouped form at a fixed width, as tall as its rows but never taller than the
/// screen allows (`maxHeight`); past that the form scrolls.
struct SettingsPane<Content: View>: View {
    @ViewBuilder var content: Content

    var body: some View {
        Form { content }
            .formStyle(.grouped)
            .frame(width: SettingsPaneMetrics.width)
            .frame(maxHeight: SettingsPaneMetrics.maxHeight)
    }
}

@MainActor
enum SettingsPaneMetrics {
    static let width: CGFloat = 480
    /// Title bar plus the toolbar tabs.
    static let chrome = CGSize(width: 0, height: 80)

    /// The tallest a tab can be and still leave the window on screen; taller forms scroll.
    static var maxHeight: CGFloat {
        guard let visible = NSScreen.main?.visibleFrame else { return .infinity }
        return WindowFit.contentSize(content: CGSize(width: width, height: CGFloat.greatestFiniteMagnitude), chrome: chrome, visible: visible).height
    }
}

/// Open at login, the shortcut, and the Claude Code hooks.
struct GeneralSettings: View {
    @Bindable var model: SettingsViewModel

    var body: some View {
        SettingsPane {
            Section {
                Toggle(L10n.t("settings.login"), isOn: Binding(get: { model.loginEnabled }, set: { model.setLogin($0) }))
            }
            Section(L10n.t("settings.shortcut")) {
                Picker(L10n.t("settings.shortcut.jump"), selection: model.binding(\.hotKey)) {
                    ForEach(HotKeyChoice.allCases, id: \.self) { choice in
                        Text(choice == .off ? L10n.t("settings.shortcut.off") : choice.label).tag(choice)
                    }
                }
                if model.preferences.value.hotKey == .controlOptionSpace {
                    Text(L10n.t("settings.shortcut.inputSourceNote")).font(.caption).foregroundStyle(.secondary)
                        .fixedSize(horizontal: false, vertical: true)
                }
                if model.app?.hotKeyAvailable == false {
                    Label(L10n.t("settings.shortcut.taken"), systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
                }
            }
            Section(L10n.t("settings.hooks")) {
                Text(model.hooksInstalled ? L10n.f("settings.hooks.installed", model.hooks.settingsURL.path) : L10n.t("settings.hooks.missing"))
                    .foregroundStyle(.secondary)
                    .textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
                HealthLine(health: model.health)
                HStack {
                    Button(L10n.t("settings.hooks.choose")) { model.chooseSettingsFile() }
                    if model.preferences.value.claudeSettingsPath != nil {
                        Button(L10n.t("settings.hooks.default")) { model.useDefaultSettingsFile() }
                    }
                }
                HStack {
                    Button(L10n.t(model.hooksInstalled ? "settings.hooks.install" : "onboarding.install")) { model.installHooks() }
                    Button(L10n.t("settings.hooks.remove")) { model.removeHooks() }.disabled(!model.hooksInstalled)
                }
                if let message = model.hookMessage {
                    Text(message).font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }
}

/// How Clawd gets your attention, and when it holds back.
struct AlertSettings: View {
    @Bindable var model: SettingsViewModel

    var body: some View {
        SettingsPane {
            Section {
                Picker(L10n.t("settings.mode"), selection: model.binding(\.alertMode)) {
                    Text(L10n.t("settings.mode.stay")).tag(AlertMode.stayUntilAcknowledged)
                    Text(L10n.t("settings.mode.once")).tag(AlertMode.notifyOnce)
                }
                if model.preferences.value.alertMode == .stayUntilAcknowledged {
                    seconds(L10n.t("settings.rebounce"), \.rebounceInterval, [10, 20, 30, 60])
                    Toggle(L10n.t("settings.rebounce.sound"), isOn: model.binding(\.soundOnRebounce))
                        .disabled(!model.preferences.value.soundEnabled)
                }
                seconds(L10n.t("settings.grace"), \.waitingGrace, [3, 5, 10])
            }
            Section(L10n.t("settings.sharing")) {
                Toggle(L10n.t("settings.sharing.enabled"), isOn: model.binding(\.quietWhileSharing))
                SharingModePicker(model: model).disabled(!model.preferences.value.quietWhileSharing)
            }
        }
    }

    private func seconds(_ title: String, _ keyPath: WritableKeyPath<AppPreferences, TimeInterval>, _ options: [Int]) -> some View {
        Picker(title, selection: model.binding(keyPath)) {
            ForEach(options, id: \.self) { Text(L10n.f("settings.seconds", $0)).tag(TimeInterval($0)) }
        }
    }
}

/// On/off, volume, and the ten sounds.
struct SoundSettings: View {
    @Bindable var model: SettingsViewModel

    var body: some View {
        SettingsPane {
            Section {
                Toggle(L10n.t("settings.sound.enabled"), isOn: model.binding(\.soundEnabled))
                Slider(value: model.binding(\.volume), in: 0...1) { Text(L10n.t("settings.volume")) }
            }
            Section(L10n.t("settings.sound.choose")) {
                SoundPicker(model: model)
            }
        }
    }
}

/// Version, updates, support link, and the test and skin tools.
struct AboutSettings: View {
    @Bindable var model: SettingsViewModel

    var body: some View {
        SettingsPane {
            Section {
                Text(L10n.f("settings.version", Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?"))
                    .foregroundStyle(.secondary)
                Button(L10n.t("settings.support")) { NSWorkspace.shared.open(SettingsViewModel.supportURL) }
            }
            if model.app?.updater != nil { updates }
            Section(L10n.t("settings.advanced")) {
                Button(L10n.t("settings.test")) { model.testAlert() }
                Button(L10n.t("settings.skin")) { model.openSkinFolder() }
                Button(L10n.t("settings.uninstall")) { model.app?.confirmUninstall() }
            }
        }
    }

    private var updates: some View {
        Section(L10n.t("settings.updates")) {
            Toggle(L10n.t("settings.updates.check"), isOn: Binding(get: { model.checksForUpdates }, set: { model.setChecksForUpdates($0) }))
            Toggle(L10n.t("settings.updates.install"), isOn: Binding(get: { model.installsUpdates }, set: { model.setInstallsUpdates($0) }))
                .disabled(!model.checksForUpdates)
            if model.installsUpdates && model.checksForUpdates {
                Text(L10n.f("settings.updates.installNote", model.app?.appName ?? "Pinch"))
                    .font(.caption).foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            HStack {
                Button(L10n.t("settings.updates.checkNow")) { model.checkForUpdates() }
                if let checked = model.lastUpdateCheck {
                    Text(L10n.f("settings.updates.lastChecked", checked.formatted(.relative(presentation: .named))))
                        .foregroundStyle(.secondary)
                }
            }
        }
    }
}

/// Opens SwiftUI content in a normal window for this menu-bar-only app. While one is open Pinch is a
/// regular app (a Dock icon, ⌘Tab, its menus with ⌘W and ⌘Q), as the user's earlier usage app does:
/// macOS then brings the window forward, where a menu-bar-only app's activation can be refused and
/// leave it behind. Back to menu-bar-only when the last one closes.
@MainActor
final class WindowPresenter {
    private var windows: [String: NSWindow] = [:]
    private var closeObservers: [String: NSObjectProtocol] = [:]

    func show<Content: View>(_ key: String, title: String, @ViewBuilder content: () -> Content) {
        showController(key, title: title) { NSHostingController(rootView: content()) }
    }

    func showController(_ key: String, title: String, make: () -> NSViewController) {
        NSApp.setActivationPolicy(.regular)
        NSApp.bringPinchForward()   // first: a window ordered front while Pinch is inactive stays behind
        if let window = windows[key] {
            window.makeKeyAndOrderFront(nil)
        } else {
            let controller = make()
            let window = NSWindow(contentViewController: controller)
            // A tab controller titles the window with the selected tab, the way Mac settings do.
            if !(controller is NSTabViewController) { window.title = title }
            window.styleMask = [.titled, .closable]
            window.isReleasedWhenClosed = false
            if controller is NSTabViewController { window.toolbarStyle = .preference }
            window.center()
            windows[key] = window
            closeObservers[key] = NotificationCenter.default.addObserver(
                forName: NSWindow.willCloseNotification, object: window, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.windowClosing(key) }
            }
            window.makeKeyAndOrderFront(nil)
        }
    }

    /// The last of Pinch's windows is closing: back to the menu bar only.
    private func windowClosing(_ key: String) {
        let othersOpen = windows.contains { $0.key != key && $0.value.isVisible }
        if !othersOpen { NSApp.setActivationPolicy(.accessory) }
    }

    func controller(_ key: String) -> NSViewController? { windows[key]?.contentViewController }

    func close(_ key: String) {
        windows[key]?.close()
    }
}
