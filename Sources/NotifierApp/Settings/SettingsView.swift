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
    var installed: [Agent: Bool] = [:]
    /// What the last install or removal said: where the backup is, or what went wrong.
    var messages: [Agent: String] = [:]
    var hooksInstalled: Bool { installed[.claude] ?? false }
    var loginEnabled = LoginItem.isEnabled
    /// Set when the login shell or launchd reports CLAUDE_CONFIG_DIR during onboarding.
    var detectedConfigPath: String?

    init(preferences: PreferencesStore, health: HealthMonitor, app: AppModel) {
        self.preferences = preferences
        self.health = health
        self.paths = app.paths
        self.app = app
        refreshInstalled()
    }

    func hooks(for agent: Agent) -> HookSetup {
        agent == .codex ? HookSetup(paths: paths, codexHome: preferences.value.codexHome) : hooks
    }

    func refreshInstalled() {
        for agent in Agent.allCases { installed[agent] = hooks(for: agent).isInstalled }
    }

    /// Always reflects the chosen settings file.
    var hooks: HookSetup { HookSetup(paths: paths, customSettingsPath: preferences.value.claudeSettingsPath) }

    func refreshHookState() {
        refreshInstalled()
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

    var detectedCodexHome: String?

    /// Uses `$CODEX_HOME` when the user has one and hasn't picked a folder yet.
    func detectCodexHome() async {
        guard preferences.value.codexHome == nil, let home = await Task.detached(operation: { CodexFinder.detectHome() }).value else { return }
        let standard = HookSetup(paths: paths, codexHome: nil).settingsURL
        guard HookSetup(paths: paths, codexHome: home).settingsURL != standard else { return }
        detectedCodexHome = home
        preferences.update { $0.codexHome = home }
        refreshHookState()
    }

    func chooseCodexHome() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.showsHiddenFiles = true
        panel.directoryURL = hooks(for: .codex).settingsURL.deletingLastPathComponent()
        panel.message = L10n.t("settings.hooks.choose.message.codex")
        guard panel.runModal() == .OK, let url = panel.url else { return }
        preferences.update { $0.codexHome = url.path }
        refreshHookState()
    }

    func useDefaultCodexHome() {
        preferences.update { $0.codexHome = nil }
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

    /// Installs a tool's hooks; false after showing an error.
    @discardableResult
    func installHooks(for agent: Agent = .claude) -> Bool {
        let setup = hooks(for: agent), wasInstalled = setup.isInstalled
        do {
            let backup = try setup.install()
            messages[agent] = backup.map { L10n.f("settings.hooks.backup", $0.path) }
            // Installing the same Codex hooks again doesn't undo the person's trust.
            if agent == .claude || !wasInstalled || app?.uses(.codex) == false { app?.toolChanged(agent, installed: true) }
            refreshHookState()
            app?.health(for: agent).runSelfTest(setup)
            return true
        } catch {
            messages[agent] = HookSetup.message(for: error, agent)
            return false
        }
    }

    func removeHooks(for agent: Agent = .claude) {
        do {
            let backup = try hooks(for: agent).uninstall()
            messages[agent] = backup.map { L10n.f("settings.hooks.backup", $0.path) }
            // Claude's status line goes with its hooks when Codex stays: nothing of an unused tool is left.
            if agent == .claude, app?.uses(.codex) == true, usageInstalled { setUsage(false) }
            app?.toolChanged(agent, installed: false)
        } catch {
            messages[agent] = HookSetup.message(for: error, agent)
        }
        refreshHookState()
    }

    func setLogin(_ enabled: Bool) {
        do {
            try LoginItem.set(enabled)
        } catch {
            messages[.claude] = L10n.f("error.generic", error.localizedDescription)
        }
        loginEnabled = LoginItem.isEnabled
        preferences.update { $0.launchAtLogin = loginEnabled }
    }

    func preview(_ soundID: String, _ kind: AlertKind) {
        app?.soundPlayer?.preview(soundID: soundID, kind: kind, volume: preferences.value.volume)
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
        let agents = preferences.value.agents
        let folders = agents.compactMap { Bundle.main.resourceURL?.appendingPathComponent("Skins/\(CharacterLook($0).skinFolder)") }
        NSWorkspace.shared.activateFileViewerSelecting(folders)
    }
}

/// "Last signal 2 min ago", or what's wrong with the hooks.
struct HealthLine: View {
    let health: HealthMonitor
    var agent = Agent.claude

    var body: some View {
        TimelineView(.periodic(from: .now, by: 30)) { context in
            switch health.hookHealth {
            case .ok:
                Text(health.lastEventAt.map { L10n.f(L10n.key("health.lastEvent", agent), MenuBuilder.elapsed(since: $0, now: context.date)) } ?? L10n.t("health.noEventYet", agent))
                    .foregroundStyle(.secondary)
            case .notInstalled: Label(L10n.t("health.notConnected", agent), systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
            case .disabled: Label(L10n.t("health.disabled", agent), systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
            case .unreadable: Label(L10n.t("health.unreadable", agent), systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
            case .untrusted: Label(L10n.t("health.untrusted", agent), systemImage: "hand.raised").foregroundStyle(.orange)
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

/// Open at login, the connected tools, the shortcut, and the menu bar.
struct GeneralSettings: View {
    @Bindable var model: SettingsViewModel

    var body: some View {
        SettingsPane {
            Section {
                Toggle(L10n.t("settings.login"), isOn: Binding(get: { model.loginEnabled }, set: { model.setLogin($0) }))
            }
            Section(L10n.t("settings.tools")) {
                ForEach(Agent.allCases, id: \.self) { ToolRow(model: model, agent: $0) }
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
            if model.preferences.value.agents.count > 1 {
                Section(L10n.t("settings.menuBar")) {
                    Picker(L10n.t("settings.menuBar.layout"), selection: model.binding(\.menuBarLayout)) {
                        ForEach(MenuBarLayout.allCases, id: \.self) { Text(L10n.t("settings.menuBar.layout.\($0.rawValue)")).tag($0) }
                    }
                    if [.claudeOnly, .codexOnly].contains(model.preferences.value.menuBarLayout) {
                        Text(L10n.t("settings.menuBar.layout.only.caption")).font(.caption).foregroundStyle(.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
            }
        }
    }
}

/// One tool: whether it's connected, and what to do about it. Its file and hooks are behind "Manage…".
struct ToolRow: View {
    @Bindable var model: SettingsViewModel
    let agent: Agent
    @State private var managing = false

    private var installed: Bool { model.installed[agent] ?? false }
    private var used: Bool { model.preferences.value.agents.contains(agent) }
    private var health: HookHealth { model.app?.health(for: agent).hookHealth ?? .ok }

    var body: some View {
        LabeledContent(L10n.name(agent)) {
            HStack {
                Text(L10n.t(status)).foregroundStyle(.secondary)
                if !installed { Button(L10n.t("codex.offer.connect")) { connect() } }
                if used || installed { Button(L10n.t("tool.manage")) { managing = true } }
            }
        }
        .sheet(isPresented: $managing) { ToolSheet(model: model, agent: agent) }
        if used || installed, health == .untrusted {
            TrustSteps()
        } else if used || installed, health != .ok, let monitor = model.app?.health(for: agent), installed {
            HealthLine(health: monitor, agent: agent)
        }
        if !managing, let message = model.messages[agent] {
            Text(message).font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private var status: String {
        if !installed { return "tool.notConnected" }
        switch health {
        case .ok: return "tool.connected"
        case .untrusted: return "tool.oneStepLeft"
        default: return "tool.problem"
        }
    }

    private func connect() {
        Task {
            if agent == .codex { await model.detectCodexHome() } else { await model.detectClaudeConfig() }
            model.installHooks(for: agent)
        }
    }
}

/// The file Pinch's hooks are in, the last signal, and connecting again or disconnecting.
struct ToolSheet: View {
    @Bindable var model: SettingsViewModel
    let agent: Agent
    @Environment(\.dismiss) private var dismiss

    private var installed: Bool { model.installed[agent] ?? false }
    private var custom: Bool { (agent == .codex ? model.preferences.value.codexHome : model.preferences.value.claudeSettingsPath) != nil }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L10n.name(agent)).font(.headline)
            if let health = model.app?.health(for: agent) { HealthLine(health: health, agent: agent) }
            Text(L10n.f("onboarding.step1.file", model.hooks(for: agent).settingsURL.path))
                .foregroundStyle(.secondary).textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
            HStack {
                if agent == .codex {
                    Button(L10n.t("settings.hooks.choose.codex")) { model.chooseCodexHome() }
                    if custom { Button(L10n.t("settings.hooks.default.codex")) { model.useDefaultCodexHome() } }
                } else {
                    Button(L10n.t("settings.hooks.choose")) { model.chooseSettingsFile() }
                    if custom { Button(L10n.t("settings.hooks.default")) { model.useDefaultSettingsFile() } }
                }
            }
            if let message = model.messages[agent] {
                Text(message).font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Divider()
            HStack {
                Button(L10n.t(installed ? "tool.reconnect" : "codex.offer.connect")) { model.installHooks(for: agent) }
                Button(L10n.t("tool.disconnect")) {
                    model.removeHooks(for: agent)
                    if model.installed[agent] == false { dismiss() }   // a failure stays here to read
                }
                .disabled(!installed)
                Spacer()
                Button(L10n.t("onboarding.done")) {
                    model.messages[agent] = nil
                    dismiss()
                }
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding(20)
        .frame(width: 440)
    }
}

/// The step only the person can do: trusting Pinch's hooks in Codex.
struct TrustSteps: View {
    @State private var copied = false

    static var text: String { (1...3).map { "\($0). " + L10n.t("codex.trust.step\($0)") }.joined(separator: "\n") }

    static func copyCommand() {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString("/hooks", forType: .string)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Label(L10n.t("codex.trust.title"), systemImage: "hand.raised").foregroundStyle(.orange)
            Text(Self.text).lineSpacing(4).fixedSize(horizontal: false, vertical: true)
            Button(L10n.t(copied ? "codex.trust.copied" : "codex.trust.copy")) {
                Self.copyCommand()
                copied = true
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
                Picker(L10n.t("settings.nameLength"), selection: model.binding(\.nameLength)) {
                    ForEach(NameLength.allCases, id: \.self) { Text(L10n.t("settings.nameLength.\($0.rawValue)")).tag($0) }
                }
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
