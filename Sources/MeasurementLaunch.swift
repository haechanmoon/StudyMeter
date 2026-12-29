import Foundation

/// Screen recording is optional. Never derive the user's timer preference
/// from a permission prompt, including a system-initiated quit and reopen.
struct MeasurementLaunch {
    let resume: Bool
    let showScreenGuide: Bool

    private static let buildKey = "screenAccess.checkedBuild"
    private static let accessKey = "screenAccess.allowed"

    init(defaults: UserDefaults, build: Int, hasRules: Bool, screenAllowed: Bool) {
        let preference = defaults.object(forKey: "measureOnOpen") as? Bool
        resume = preference ?? hasRules  // 1.0 started automatically.

        let previous = defaults.integer(forKey: Self.buildKey)
        // 2.0.3 and earlier had no permission history. Identify returning
        // users without opening a chat title or reading their study log.
        let wasUsing = previous == 0 ? preference != nil || hasRules : defaults.bool(forKey: Self.accessKey)
        showScreenGuide = build > previous && wasUsing && !screenAllowed
        defaults.set(build, forKey: Self.buildKey)
        Self.recordScreenAccess(screenAllowed, defaults: defaults)
    }

    static func recordScreenAccess(_ allowed: Bool, defaults: UserDefaults) {
        defaults.set(allowed, forKey: accessKey)
    }
}
