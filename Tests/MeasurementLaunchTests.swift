import Foundation

func runMeasurementLaunchTests() {
    let name = "StudyMeter.LaunchTests." + UUID().uuidString
    let prefs = UserDefaults(suiteName: name)!
    defer { prefs.removePersistentDomain(forName: name) }
    func launch(_ build: Int, screen: Bool, rules: Bool = false) -> MeasurementLaunch {
        MeasurementLaunch(defaults: prefs, build: build, hasRules: rules, screenAllowed: screen)
    }

    let first = launch(20004, screen: false)
    check("New users start at the first welcome page", first.welcome == .welcome)
    WelcomeStep.permissions.save(in: prefs)
    let consentReopen = launch(20004, screen: true)
    check("Reopen from permissions returns to setup, without starting",
          consentReopen.welcome == .permissions && !consentReopen.resume && !consentReopen.showScreenGuide)
    WelcomeStep.classification.save(in: prefs)
    check("Pending steps survive an update without a competing screen sheet",
          launch(20005, screen: false).welcome == .classification && !launch(20005, screen: false).showScreenGuide)
    WelcomeStep.ready.save(in: prefs)
    check("The last page waits for the explicit start action", launch(20005, screen: false).welcome == .ready)
    WelcomeStep.finish(in: prefs)
    let skipped = launch(20005, screen: false)
    check("Skip keeps the timer off and does not show setup again", skipped.welcome == nil && !skipped.resume)
    prefs.set(true, forKey: "measureOnOpen")
    let completed = launch(20006, screen: false, rules: true)
    check("Completed setup retains automatic measurement", completed.welcome == nil && completed.resume)
    prefs.removePersistentDomain(forName: name)
    prefs.set(20103, forKey: "screenAccess.checkedBuild")
    check("An earlier install without recordings does not repeat setup", launch(20104, screen: false).welcome == nil)
    check("First install has no update guide and no auto-start", !first.showScreenGuide && !first.resume)
    check("Never-authorized new install skips later prompts", !launch(20005, screen: false).showScreenGuide)
    prefs.removePersistentDomain(forName: name)
    prefs.set(false, forKey: "measureOnOpen")
    let stopped = launch(20004, screen: false, rules: true)
    check("2.0.3 upgrade notices missing access even when stopped", stopped.welcome == nil && stopped.showScreenGuide && !stopped.resume)
    check("No repeat on relaunch after postponing", !launch(20004, screen: false).showScreenGuide)
    check("No new prompt while access stays off", !launch(20005, screen: false).showScreenGuide)
    MeasurementLaunch.recordScreenAccess(true, defaults: prefs)
    let lost = launch(20006, screen: false)
    check("Grant during a session survives in update history", lost.showScreenGuide && !lost.resume)
    let restored = launch(20006, screen: true, rules: true)
    check("System relaunch after approval respects manual stop", !restored.resume && !restored.showScreenGuide)
    prefs.set(true, forKey: "measureOnOpen")
    let updated = launch(20007, screen: true)
    check("Upgrade with intact permission stays quiet", updated.resume && !updated.showScreenGuide)
    let active = launch(20008, screen: false)
    check("Time measurement continues through missing permission", active.resume && active.showScreenGuide)
    check("Restart with approval resumes an active timer", launch(20008, screen: true).resume)
    MeasurementLaunch.recordScreenAccess(false, defaults: prefs)
    check("Turning access off deliberately suppresses next upgrade guide", !launch(20009, screen: false).showScreenGuide)
    prefs.removePersistentDomain(forName: name)
    let legacy = launch(20004, screen: false, rules: true)
    check("Legacy automatic measurement is retained", legacy.welcome == nil && legacy.resume && legacy.showScreenGuide)
    prefs.removePersistentDomain(forName: name)
    prefs.set(false, forKey: "measureOnOpen")
    check("Existing idle install with permission has no guide", !launch(20004, screen: true).showScreenGuide)
}
