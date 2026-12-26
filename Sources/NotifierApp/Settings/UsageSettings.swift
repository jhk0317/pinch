import NotifierCore
import SwiftUI

/// Usage (spec §5.11): Pinch's status line on or off, where the numbers show, and the thresholds
/// the user sets for Clawd's short jumps.
struct UsageSettings: View {
    @Bindable var model: SettingsViewModel

    var body: some View {
        SettingsPane {
            if model.preferences.value.agents.contains(.claude) {
              Section(model.preferences.value.agents.count > 1 ? "Claude Code" : "") {
                Toggle(L10n.t("settings.usage.show"), isOn: Binding(get: { model.usageInstalled }, set: { model.setUsage($0) }))
                if let message = model.usageMessage {
                    Text(message).font(.caption).foregroundStyle(.red).textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                }
                Button(L10n.t("menu.usageDetails")) { model.app?.openUsagePage() }
              }
            }
            if model.preferences.value.agents.contains(.codex) {
                Section(model.preferences.value.agents.count > 1 ? "Codex" : "") {
                    Toggle(L10n.t("settings.usage.show.codex"), isOn: model.binding(\.codexUsage))
                    Button(L10n.t("menu.usageDetails", .codex)) { model.app?.openUsagePage(.codex) }
                }
            }
            Section {
                Picker(L10n.t("settings.usage.refresh"), selection: model.binding(\.usageRefreshInterval)) {
                    ForEach(UsageRefreshPolicy.intervals, id: \.self) { seconds in
                        Text(L10n.t("settings.usage.refresh.\(Int(seconds))")).tag(seconds)
                    }
                    Text(L10n.t("settings.usage.refresh.off")).tag(TimeInterval(0))
                }
                if model.preferences.value.agents.contains(.claude) {
                    Toggle(L10n.t(model.preferences.value.agents.count > 1 ? "settings.usage.startNextSession.both" : "settings.usage.startNextSession"),
                           isOn: model.binding(\.startNextSession))
                        .disabled(!model.usageInstalled)
                    Text(L10n.t("settings.usage.startNextSession.caption")).font(.caption).foregroundStyle(.secondary)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            Section(L10n.t("settings.usage.display")) {
                Picker(L10n.t(model.preferences.value.agents == [.claude] ? "settings.usage.menuBar" : "settings.usage.menuBar.any"), selection: model.binding(\.usageMenuBar)) {
                    Text(L10n.t("settings.usage.menuBar.always")).tag(UsageMenuBarMode.always)
                    Text(L10n.t("settings.usage.menuBar.whenWarning")).tag(UsageMenuBarMode.whenWarning)
                    Text(L10n.t("settings.usage.menuBar.off")).tag(UsageMenuBarMode.off)
                }
                Picker(L10n.t("settings.usage.menuBarFigure"), selection: model.binding(\.usageMenuBarFigure)) {
                    ForEach(UsageMenuBarFigure.allCases, id: \.self) { figure in
                        Text(L10n.t("settings.usage.menuBarFigure.\(figure.rawValue)")).tag(figure)
                    }
                }
                .disabled(model.preferences.value.usageMenuBar == .off)
                if !model.preferences.value.agents.contains(.claude) {
                    EmptyView()
                } else if model.usageChained {
                    Toggle(L10n.t("settings.usage.underOwnLine"), isOn: model.binding(\.usageUnderOwnLine))
                } else {
                    Toggle(L10n.t("settings.usage.terminal"), isOn: model.binding(\.usageInTerminal))
                }
            }
            Section(L10n.t("settings.usage.alerts")) {
                ThresholdEditor(title: L10n.t("usage.session"), values: model.binding(\.sessionThresholds))
                ThresholdEditor(title: L10n.t("usage.weekly"), values: model.binding(\.weeklyThresholds))
                Toggle(L10n.t("settings.usage.limitBack"), isOn: model.binding(\.usageLimitBack))
            }
        }
    }
}

/// The thresholds of one window: each a removable chip, plus a field to add a percentage (1–100).
struct ThresholdEditor: View {
    let title: String
    @Binding var values: [Int]
    @State private var draft = ""

    var body: some View {
        LabeledContent(title) {
            HStack(spacing: 6) {
                if values.isEmpty {
                    Text(L10n.t("settings.usage.none")).foregroundStyle(.secondary)
                }
                ForEach(values, id: \.self) { value in
                    Button {
                        values = values.filter { $0 != value }
                    } label: {
                        HStack(spacing: 3) {
                            Text("\(value)%").monospacedDigit()
                            Image(systemName: "xmark").font(.system(size: 8, weight: .bold))
                        }
                    }
                    .buttonStyle(.bordered)
                    .controlSize(.small)
                    .help(L10n.f("settings.usage.remove", value))
                }
                TextField("", text: $draft, prompt: Text("%"))
                    .accessibilityLabel(L10n.f("settings.usage.addFor", title))
                    .frame(width: 44)
                    .multilineTextAlignment(.trailing)
                    .onSubmit(add)
                Button(L10n.t("settings.usage.add"), action: add)
                    .controlSize(.small)
                    .disabled(parsed == nil)
            }
        }
    }

    private var parsed: Int? {
        guard let value = Int(draft.trimmingCharacters(in: .whitespaces).trimmingCharacters(in: CharacterSet(charactersIn: "%"))),
              (1...100).contains(value) else { return nil }
        return value
    }

    private func add() {
        guard let value = parsed else { return }
        values = UsageThresholds.normalized(values + [value])
        draft = ""
    }
}
