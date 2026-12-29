import Foundation

/// Only a first installation writes a pending step. A permission change can
/// quit and reopen the app before the user has finished setting it up.
enum WelcomeStep: Int, CaseIterable {
    case welcome, permissions, classification, ready

    private static let key = "welcome.step"

    static func pending(in defaults: UserDefaults, isNew: Bool) -> WelcomeStep? {
        if let saved = defaults.object(forKey: key) as? Int { return Self(rawValue: saved) }
        guard isNew else { return nil }
        welcome.save(in: defaults)
        return .welcome
    }

    func save(in defaults: UserDefaults) { defaults.set(rawValue, forKey: Self.key) }
    static func finish(in defaults: UserDefaults) { defaults.set(-1, forKey: key) }
}

/// Screen recording is optional. Never derive the user's timer preference
/// from a permission prompt, including a system-initiated quit and reopen.
struct MeasurementLaunch {
    let welcome: WelcomeStep?
    let resume: Bool
    let showScreenGuide: Bool

    private static let buildKey = "screenAccess.checkedBuild"
    private static let accessKey = "screenAccess.allowed"

    init(defaults: UserDefaults, build: Int, hasRules: Bool, screenAllowed: Bool) {
        let preference = defaults.object(forKey: "measureOnOpen") as? Bool
        let previous = defaults.integer(forKey: Self.buildKey)
        welcome = WelcomeStep.pending(in: defaults, isNew: previous == 0 && preference == nil && !hasRules)
        resume = welcome == nil && (preference ?? hasRules)  // 1.0 started automatically.

        // 2.0.3 and earlier had no permission history. Identify returning
        // users without opening a chat title or reading their study log.
        let wasUsing = previous == 0 ? preference != nil || hasRules : defaults.bool(forKey: Self.accessKey)
        showScreenGuide = welcome == nil && build > previous && wasUsing && !screenAllowed
        defaults.set(build, forKey: Self.buildKey)
        Self.recordScreenAccess(screenAllowed, defaults: defaults)
    }

    static func recordScreenAccess(_ allowed: Bool, defaults: UserDefaults) {
        defaults.set(allowed, forKey: accessKey)
    }
}
