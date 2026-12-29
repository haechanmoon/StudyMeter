import AppKit
import Carbon.HIToolbox
import ScreenCaptureKit

/// The ordinary app and site rules always win. Do not inspect a Chrome page
/// when its URL was private, unknown or unavailable.
enum WindowStudy {
    private static let blockedIDs = [
        "com.google.chrome", "org.chromium.chromium", "com.apple.safari", "org.mozilla.firefox",
        "com.microsoft.edgemac", "com.brave.browser", "company.thebrowser.browser",
        "com.apple.passwords", "com.apple.keychainaccess", "com.1password.", "com.agilebits.",
        "com.bitwarden.", "com.apple.mail", "com.apple.systempreferences", "com.apple.finder",
        "com.apple.securityagent", "com.apple.loginwindow", "com.apple.systemuiserver",
        "com.apple.mobilesms", "com.tinyspeck.slackmacgap", "local.studymeter"
    ]
    static func eligible(app: String, bundleID: String?, classification: Category) -> Bool {
        guard classification == .unclear, !app.isEmpty, let id = bundleID?.lowercased(), !id.isEmpty,
              !Classifier.isChrome(app), !SiteRules.isExcludedApp(app) else { return false }
        return !blockedIDs.contains(where: { id.hasPrefix($0) })
    }

    static func captureSize(_ size: CGSize) -> (width: Int, height: Int)? {
        guard size.width.isFinite, size.height.isFinite, min(size.width, size.height) >= 160 else { return nil }
        let scale = min(1.5, 1280 / max(size.width, size.height))
        return (max(1, Int(size.width * scale)), max(1, Int(size.height * scale)))
    }

    // The compositor lists windows front to back. Validate layer and owner
    // before callers read a window ID or a ChatGPT window title. Never fall through to a background window or an entire display.
    @MainActor static func foregroundInfo(_ pid: pid_t) -> [String: Any]? {
        guard !Task.isCancelled, !InputActivity.isLocked(), !IsSecureEventInputEnabled(),
              pid != ProcessInfo.processInfo.processIdentifier,
              NSWorkspace.shared.frontmostApplication?.processIdentifier == pid,
              let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements],
                                                        kCGNullWindowID) as? [[String: Any]] else { return nil }
        let first = windows.first {
            ($0[kCGWindowLayer as String] as? Int) == 0 &&
            ($0[kCGWindowAlpha as String] as? Double ?? 1) > 0
        }
        guard let first, first[kCGWindowOwnerPID as String] as? pid_t == pid else { return nil }
        return first
    }

    @MainActor private static func foregroundWindow(_ pid: pid_t) -> CGWindowID? {
        foregroundInfo(pid)?[kCGWindowNumber as String] as? CGWindowID
    }

    @MainActor static func recognizesStudy(pid: pid_t) async -> Bool {
        guard CGPreflightScreenCaptureAccess(), let id = foregroundWindow(pid) else { return false }
        do {
            let content = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true)
            guard let window = content.windows.first(where: { $0.windowID == id }),
                  window.owningApplication?.processID == pid, window.isOnScreen,
                  let size = captureSize(window.frame.size), foregroundWindow(pid) == id else { return false }
            let filter = SCContentFilter(desktopIndependentWindow: window)
            let config = SCStreamConfiguration()
            config.width = size.width
            config.height = size.height
            config.showsCursor = false
            config.capturesAudio = false
            let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
            guard foregroundWindow(pid) == id else { return false }
            let matched = try await analyze(image)
            return !Task.isCancelled && matched
        } catch {
            // A disappearing window or a permission change leaves this minute unclassified.
            return false
        }
    }

    /// A non-isolated async function runs Vision off the main actor.
    nonisolated private static func analyze(_ image: CGImage) async throws -> Bool {
        try Task.checkCancellation()
        return try StudyOCR.recognizesStudy(image)
    }
}
