import AppKit
import Carbon.HIToolbox

enum ChatWindow {
    static func permitted(id: String?, name: String?) -> Bool {
        id == "com.openai.chat" || (id == "com.openai.codex" && name == "ChatGPT")
    }

    // No prompts, no OCR, no access to messages. Only the foreground window's title.
    @MainActor static func read(_ app: NSRunningApplication) -> String? {
        guard permitted(id: app.bundleIdentifier, name: app.localizedName) else { return nil }
        let pid = app.processIdentifier
        func inFront() -> Bool {
            !Task.isCancelled && !InputActivity.isLocked() && !IsSecureEventInputEnabled() &&
                NSWorkspace.shared.frontmostApplication?.processIdentifier == pid
        }
        guard inFront() else { return nil }
        if CGPreflightScreenCaptureAccess(),
           let window = WindowStudy.foregroundInfo(pid),
           let title = ChatTitle.clean(window[kCGWindowName as String] as? String),
           inFront() { return title }

        // Some window managers only provide AXTitle. Use existing permission only.
        guard inFront(), AXIsProcessTrusted() else { return nil }
        let owner = AXUIElementCreateApplication(pid)
        AXUIElementSetMessagingTimeout(owner, 0.35)
        var focused: CFTypeRef?
        guard AXUIElementCopyAttributeValue(owner, kAXFocusedWindowAttribute as CFString, &focused) == .success,
              let focused, CFGetTypeID(focused) == AXUIElementGetTypeID() else { return nil }
        let window = focused as! AXUIElement
        AXUIElementSetMessagingTimeout(window, 0.35)
        var title: CFTypeRef?
        guard AXUIElementCopyAttributeValue(window, kAXTitleAttribute as CFString, &title) == .success, inFront() else { return nil }
        return ChatTitle.clean(title as? String)
    }
}
