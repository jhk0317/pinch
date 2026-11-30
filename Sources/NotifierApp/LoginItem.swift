import ServiceManagement

/// "Open at login" via the system login-item service.
@MainActor
enum LoginItem {
    static var isEnabled: Bool { SMAppService.mainApp.status == .enabled }

    static func set(_ enabled: Bool) throws {
        if enabled {
            try SMAppService.mainApp.register()
        } else {
            try SMAppService.mainApp.unregister()
        }
    }

    /// Turns "Open at login" off if it was ever registered (uninstall).
    static func disable() throws {
        switch SMAppService.mainApp.status {
        case .notRegistered, .notFound: return
        default: try SMAppService.mainApp.unregister()
        }
    }
}
