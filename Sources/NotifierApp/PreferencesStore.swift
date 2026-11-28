import Foundation
import NotifierCore

/// `AppPreferences` persisted as JSON in UserDefaults.
@MainActor
final class PreferencesStore {
    static let key = "preferences.v1"

    private let defaults: UserDefaults
    private(set) var value: AppPreferences
    var onChange: (() -> Void)?

    init(defaults: UserDefaults = .standard) {
        self.defaults = defaults
        if let data = defaults.data(forKey: Self.key),
           let stored = try? JSONDecoder().decode(AppPreferences.self, from: data) {
            value = stored
        } else {
            value = AppPreferences()
        }
    }

    func update(_ change: (inout AppPreferences) -> Void) {
        var next = value
        change(&next)
        guard next != value else { return }
        value = next
        if let data = try? JSONEncoder().encode(next) { defaults.set(data, forKey: Self.key) }
        onChange?()
    }
}
