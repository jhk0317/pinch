import Foundation

/// Localized UI copy from Resources/{en,ko}.lproj/Localizable.strings.
enum L10n {
    static func t(_ key: String) -> String {
        NSLocalizedString(key, bundle: .main, comment: "")
    }

    static func f(_ key: String, _ arguments: CVarArg...) -> String {
        String(format: t(key), arguments: arguments)
    }
}
