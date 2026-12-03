import AppKit
import SwiftUI

/// The settings window's tabs, in toolbar order.
enum SettingsTab: CaseIterable {
    case general, alerts, usage, sound, about

    var titleKey: String {
        switch self {
        case .general: "settings.general"
        case .alerts: "settings.alerts"
        case .usage: "settings.usage"
        case .sound: "settings.sound"
        case .about: "settings.about"
        }
    }

    var symbol: String {
        switch self {
        case .general: "gearshape"
        case .alerts: "bell.badge"
        case .usage: "gauge.with.dots.needle.50percent"
        case .sound: "speaker.wave.2"
        case .about: "info.circle"
        }
    }
}

/// Mac-style settings: toolbar tabs, the window titled with the selected tab. Each tab's SwiftUI size
/// (capped to the screen in SettingsPane) drives the window size, including when a tab's rows change.
@MainActor
final class SettingsTabController: NSTabViewController {
    init(model: SettingsViewModel) {
        super.init(nibName: nil, bundle: nil)
        tabStyle = .toolbar
        for tab in SettingsTab.allCases {
            let pane: NSViewController = switch tab {
            case .general: NSHostingController(rootView: GeneralSettings(model: model))
            case .alerts: NSHostingController(rootView: AlertSettings(model: model))
            case .usage: NSHostingController(rootView: UsageSettings(model: model))
            case .sound: NSHostingController(rootView: SoundSettings(model: model))
            case .about: NSHostingController(rootView: AboutSettings(model: model))
            }
            pane.title = L10n.t(tab.titleKey)
            let item = NSTabViewItem(viewController: pane)
            item.label = L10n.t(tab.titleKey)
            item.image = NSImage(systemSymbolName: tab.symbol, accessibilityDescription: nil)
            addTabViewItem(item)
        }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is not used") }
}
