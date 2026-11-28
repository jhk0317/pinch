import AppKit
import NotifierCore
import SwiftUI

/// First run (spec §5.7): install hooks with consent, pick a sound, see a test alert.
struct OnboardingView: View {
    @Bindable var model: SettingsViewModel
    var onFinish: () -> Void
    @State private var step = 1
    @State private var installed = false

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
        .frame(width: 520)
        .fixedSize(horizontal: false, vertical: true)
    }

    private var install: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(L10n.t("onboarding.step1.body"))
                .fixedSize(horizontal: false, vertical: true)
            Text(L10n.f("onboarding.step1.file", model.hooks.settingsURL.path)).font(.callout.monospaced()).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
            Text(L10n.f("onboarding.step1.events", HookInstaller.events.joined(separator: ", "))).font(.caption).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            if let message = model.hookMessage {
                Text(message).font(.caption).foregroundStyle(installed ? Color.secondary : Color.red).textSelection(.enabled)
            }
            HStack {
                Spacer()
                Button(L10n.t("onboarding.skip")) { step = 2 }
                if installed {
                    Button(L10n.t("onboarding.next")) { step = 2 }.keyboardShortcut(.defaultAction)
                } else {
                    Button(L10n.t("onboarding.install")) {
                        installed = model.installHooks()
                    }.keyboardShortcut(.defaultAction)
                }
            }
        }
    }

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

    private var sharing: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(L10n.t("sharing.title")).font(.headline)
            Text(L10n.t("sharing.body")).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            SharingModePicker(model: model)
            HStack {
                Spacer()
                Button(L10n.t("onboarding.next")) { step = 4 }.keyboardShortcut(.defaultAction)
            }
        }
    }

    private var tryIt: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(L10n.t("onboarding.step3.title")).font(.headline)
            Text(L10n.t("onboarding.step3.body"))
                .fixedSize(horizontal: false, vertical: true)
            HStack {
                Button(L10n.t("onboarding.test")) {
                    model.testAlert()
                    // Ask for Automation access now, in context, instead of on the first real alert.
                    if AppleScriptRunner.isRunning(KnownApp.iterm) {
                        AppleScriptRunner.run("tell application id \"\(KnownApp.iterm)\" to get version")
                    }
                }
                Spacer()
                Button(L10n.t("onboarding.done")) {
                    model.preferences.update { $0.onboardingDone = true }
                    onFinish()
                }.keyboardShortcut(.defaultAction)
            }
        }
    }
}
