import AppKit
import NotifierCore
import SwiftUI

/// First run (spec §5.7): install hooks with consent, pick a sound, choose the screen-sharing quiet,
/// then prove the whole path works with a real Claude Code event.
struct OnboardingView: View {
    @Bindable var model: SettingsViewModel
    var onFinish: () -> Void
    @State private var step = 1
    @State private var installed = false
    @State private var waitingSince = Date()
    @State private var openAtLogin = true
    /// Also add Pinch's status line, for usage (spec §5.11).
    @State private var alsoUsage = true
    /// The tools to connect: the ones found, or both when neither is.
    @State private var chosen: Set<Agent> = []

    static let signalHintAfter: TimeInterval = 120

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L10n.t(words("onboarding.title"))).font(.title2.bold())
                .fixedSize(horizontal: false, vertical: true)
            switch step {
            case 1: install
            case 2: sound
            case 3: sharing
            default: tryIt
            }
        }
        .padding(24)
        .frame(width: 540)
        .fixedSize(horizontal: false, vertical: true)
    }

    /// The words for the tools in play: Claude Code's, Codex's, or both's.
    private func words(_ key: String) -> String {
        let agents = Set(model.preferences.value.agents)
        return agents == [.claude] ? key : agents == [.codex] ? key + ".codex" : key + ".both"
    }

    private var anyInstalled: Bool { model.installed.values.contains(true) }

    // MARK: 1. hooks

    private var install: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(L10n.t(words("onboarding.step1.body")))
                .fixedSize(horizontal: false, vertical: true)
            if let detected = model.detectedConfigPath {
                Label(L10n.f("onboarding.configDir", detected), systemImage: "folder.badge.gearshape")
                    .font(.callout)
                    .fixedSize(horizontal: false, vertical: true)
            }
            ForEach(Agent.allCases, id: \.self) { agent in tool(agent) }
            if let message = model.usageMessage {
                Text(message).font(.caption).foregroundStyle(.red).textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
            }
            if !installed, chosen.contains(.claude) {
                Toggle(L10n.t("onboarding.usage"), isOn: $alsoUsage)
                    .fixedSize(horizontal: false, vertical: true)
            }
            if installed { selfTestLine }
            HStack {
                if chosen.contains(.claude) {
                    Button(L10n.t("settings.hooks.choose")) { model.chooseSettingsFile() }.disabled(installed)
                }
                Spacer()
                Button(L10n.t("onboarding.skip")) { step = 2 }
                if installed {
                    Button(L10n.t("onboarding.next")) { step = 2 }.keyboardShortcut(.defaultAction)
                } else {
                    Button(L10n.t("onboarding.install")) {
                        model.preferences.update { $0.agents = chosen.sorted() }
                        // Every one, even after a failure: each says what went wrong under its own name.
                        let results = chosen.sorted().map { model.installHooks(for: $0) }
                        installed = !results.contains(false)
                        if model.hooksInstalled && chosen.contains(.claude) && alsoUsage { model.setUsage(true) }
                    }.keyboardShortcut(.defaultAction).disabled(chosen.isEmpty)
                }
            }
        }
        .task {
            let found = Agent.allCases.filter { model.hooks(for: $0).toolFound }
            chosen = Set(found.isEmpty ? Agent.allCases : found)
            if chosen.contains(.claude) { await model.detectClaudeConfig() }
            if chosen.contains(.codex) { await model.detectCodexHome() }
        }
    }

    /// A tool's checkbox, the file Pinch changes for it, and the events it adds.
    @ViewBuilder private func tool(_ agent: Agent) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Toggle(L10n.name(agent), isOn: Binding(
                get: { chosen.contains(agent) }, set: { if $0 { chosen.insert(agent) } else { chosen.remove(agent) } }))
                .disabled(installed)
            if chosen.contains(agent) {
                Group {
                    Text(L10n.f("onboarding.step1.file", model.hooks(for: agent).settingsURL.path)).font(.callout.monospaced()).textSelection(.enabled)
                    Text(L10n.f("onboarding.step1.events", HookInstaller.events(for: agent).joined(separator: ", "))).font(.caption).foregroundStyle(.secondary)
                    if let message = model.messages[agent] {
                        Text(message).font(.caption).foregroundStyle(model.installed[agent] == true ? Color.secondary : Color.red).textSelection(.enabled)
                    }
                }
                .fixedSize(horizontal: false, vertical: true)
                .padding(.leading, 20)
            }
        }
    }

    @ViewBuilder private var selfTestLine: some View {
        // One helper serves both tools, so one check speaks for it.
        switch (chosen.contains(.claude) ? model.health : model.app?.codexHealth ?? model.health).selfTest {
        case .running: Label(L10n.t("onboarding.selfTest.running"), systemImage: "hourglass").foregroundStyle(.secondary)
        case .passed: Label(L10n.t("onboarding.selfTest.passed"), systemImage: "checkmark.circle.fill").foregroundStyle(.green)
        case .failed: Label(L10n.t("onboarding.selfTest.failed"), systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange)
        case .idle: EmptyView()
        }
    }

    // MARK: 2. sound

    private var sound: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(L10n.t("onboarding.step2.title")).font(.headline)
            Text(L10n.t("onboarding.step2.body")).foregroundStyle(.secondary)
            SoundPicker(model: model)
            HStack {
                Spacer()
                Button(L10n.t("onboarding.next")) { step = 3 }.keyboardShortcut(.defaultAction)
            }
        }
    }

    // MARK: 3. screen sharing

    private var sharing: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(L10n.t("sharing.title")).font(.headline)
            Text(L10n.t("sharing.body")).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            SharingModePicker(model: model)
            HStack {
                Spacer()
                Button(L10n.t("onboarding.next")) {
                    waitingSince = Date()
                    step = 4
                }.keyboardShortcut(.defaultAction)
            }
        }
    }

    // MARK: 4. a real signal

    private var tryIt: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(L10n.t("onboarding.step3.title")).font(.headline)
            if installed || anyInstalled {
                ForEach(Agent.allCases.filter { model.installed[$0] == true }, id: \.self) { agent in
                    if agent == .codex, model.app?.codexHealth.lastInteractiveEventAt == nil {
                        Label(L10n.t("codex.trust.body"), systemImage: "hand.raised").fixedSize(horizontal: false, vertical: true)
                    }
                    Text(L10n.t("onboarding.signal.ask", agent)).fixedSize(horizontal: false, vertical: true)
                    TimelineView(.periodic(from: .now, by: 1)) { context in signalStatus(agent, now: context.date) }
                }
            } else {
                Label(L10n.t(words("onboarding.signal.skipped")), systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Divider()
            Text(L10n.t("onboarding.step3.body")).foregroundStyle(.secondary).font(.callout)
                .fixedSize(horizontal: false, vertical: true)
            Toggle(L10n.t("settings.login"), isOn: $openAtLogin)
            HStack {
                Button(L10n.t("onboarding.test")) {
                    model.testAlert()
                    // Ask for Automation access now, in context, instead of on the first real alert.
                    // Each running copy by its path: by bundle id, a second copy of iTerm would be launched.
                    for copy in [KnownApp.iterm, KnownApp.terminal].flatMap(AppleScriptRunner.runningCopies(of:)) {
                        AppleScriptRunner.run("tell \(ScriptApp.path(copy.path).specifier) to get version")
                    }
                }
                Spacer()
                Button(L10n.t("onboarding.done")) {
                    if openAtLogin != model.loginEnabled { model.setLogin(openAtLogin) }
                    model.preferences.update { $0.onboardingDone = true }
                    model.refreshHookState()
                    onFinish()
                }.keyboardShortcut(.defaultAction)
            }
        }
    }

    @ViewBuilder private func signalStatus(_ agent: Agent, now: Date) -> some View {
        if let last = model.app?.health(for: agent).lastInteractiveEventAt, last >= waitingSince {
            Label(L10n.t("onboarding.signal.received", agent), systemImage: "checkmark.circle.fill").foregroundStyle(.green)
        } else if now.timeIntervalSince(waitingSince) < Self.signalHintAfter {
            Label(L10n.t("onboarding.signal.waiting", agent), systemImage: "antenna.radiowaves.left.and.right").foregroundStyle(.secondary)
        } else {
            Label(L10n.t("onboarding.signal.hint", agent), systemImage: "questionmark.circle").foregroundStyle(.orange)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}
