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

    static let signalHintAfter: TimeInterval = 120

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L10n.t("onboarding.title")).font(.title2.bold())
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

    // MARK: 1. hooks

    private var install: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(L10n.t("onboarding.step1.body"))
                .fixedSize(horizontal: false, vertical: true)
            if let detected = model.detectedConfigPath {
                Label(L10n.f("onboarding.configDir", detected), systemImage: "folder.badge.gearshape")
                    .font(.callout)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Text(L10n.f("onboarding.step1.file", model.hooks.settingsURL.path)).font(.callout.monospaced()).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
            Text(L10n.f("onboarding.step1.events", HookInstaller.events.joined(separator: ", "))).font(.caption).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            if let message = model.hookMessage {
                Text(message).font(.caption).foregroundStyle(installed ? Color.secondary : Color.red).textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
            }
            if let message = model.usageMessage {
                Text(message).font(.caption).foregroundStyle(.red).textSelection(.enabled)
                    .fixedSize(horizontal: false, vertical: true)
            }
            if !installed {
                Toggle(L10n.t("onboarding.usage"), isOn: $alsoUsage)
                    .fixedSize(horizontal: false, vertical: true)
            }
            if installed { selfTestLine }
            HStack {
                Button(L10n.t("settings.hooks.choose")) { model.chooseSettingsFile() }.disabled(installed)
                Spacer()
                Button(L10n.t("onboarding.skip")) { step = 2 }
                if installed {
                    Button(L10n.t("onboarding.next")) { step = 2 }.keyboardShortcut(.defaultAction)
                } else {
                    Button(L10n.t("onboarding.install")) {
                        installed = model.installHooks()
                        if installed && alsoUsage { model.setUsage(true) }
                    }.keyboardShortcut(.defaultAction)
                }
            }
        }
        .task { await model.detectClaudeConfig() }
    }

    @ViewBuilder private var selfTestLine: some View {
        switch model.health.selfTest {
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
            if installed || model.hooksInstalled {
                Text(L10n.t("onboarding.signal.ask")).fixedSize(horizontal: false, vertical: true)
                TimelineView(.periodic(from: .now, by: 1)) { context in signalStatus(now: context.date) }
            } else {
                Label(L10n.t("onboarding.signal.skipped"), systemImage: "exclamationmark.triangle").foregroundStyle(.orange)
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

    @ViewBuilder private func signalStatus(now: Date) -> some View {
        if let last = model.health.lastInteractiveEventAt, last >= waitingSince {
            Label(L10n.t("onboarding.signal.received"), systemImage: "checkmark.circle.fill").foregroundStyle(.green)
        } else if now.timeIntervalSince(waitingSince) < Self.signalHintAfter {
            Label(L10n.t("onboarding.signal.waiting"), systemImage: "antenna.radiowaves.left.and.right").foregroundStyle(.secondary)
        } else {
            Label(L10n.t("onboarding.signal.hint"), systemImage: "questionmark.circle").foregroundStyle(.orange)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}
