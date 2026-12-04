import AppKit

/// The menus Pinch shows in the menu bar while one of its windows is open (it's a regular app then,
/// see `WindowPresenter`): ⌘W closes the window, ⌘Q quits, and ⌘C, ⌘V, ⌘X, ⌘A, ⌘Z work in text fields.
@MainActor
enum MainMenu {
    static func make(appName: String) -> NSMenu {
        let main = NSMenu()
        let app = NSMenu(title: appName)   // the first item is the app menu, titled with the app's name
        app.addItem(NSMenuItem(title: L10n.f("mainMenu.hide", appName), action: #selector(NSApplication.hide(_:)), keyEquivalent: "h"))
        app.addItem(.separator())
        app.addItem(NSMenuItem(title: L10n.f("mainMenu.quit", appName), action: #selector(NSApplication.terminate(_:)), keyEquivalent: "q"))
        main.addItem(submenu(app))
        let edit = NSMenu(title: L10n.t("mainMenu.edit"))
        edit.addItem(item("mainMenu.undo", Selector(("undo:")), "z"))
        edit.addItem(item("mainMenu.redo", Selector(("redo:")), "z", [.command, .shift]))
        edit.addItem(.separator())
        edit.addItem(item("mainMenu.cut", #selector(NSText.cut(_:)), "x"))
        edit.addItem(item("mainMenu.copy", #selector(NSText.copy(_:)), "c"))
        edit.addItem(item("mainMenu.paste", #selector(NSText.paste(_:)), "v"))
        edit.addItem(item("mainMenu.selectAll", #selector(NSText.selectAll(_:)), "a"))
        main.addItem(submenu(edit))
        let window = NSMenu(title: L10n.t("mainMenu.window"))
        window.addItem(item("mainMenu.close", #selector(NSWindow.performClose(_:)), "w"))
        main.addItem(submenu(window))
        return main
    }

    private static func submenu(_ menu: NSMenu) -> NSMenuItem {
        let item = NSMenuItem(title: menu.title, action: nil, keyEquivalent: "")
        item.submenu = menu
        return item
    }

    private static func item(_ key: String, _ action: Selector, _ keyEquivalent: String,
                             _ modifiers: NSEvent.ModifierFlags = .command) -> NSMenuItem {
        let item = NSMenuItem(title: L10n.t(key), action: action, keyEquivalent: keyEquivalent)
        item.keyEquivalentModifierMask = modifiers
        return item
    }
}

extension NSApplication {
    /// Brings Pinch's window or alert to the front. Pinch isn't the active app while its menu is open,
    /// and macOS 14's cooperative `activate()` may be refused then, leaving the window behind the app in
    /// front (and ⌘W going to that app). These open only from a click in Pinch's own menu, so Pinch
    /// takes the front outright.
    func bringPinchForward() {
        activate(ignoringOtherApps: true)
    }
}
