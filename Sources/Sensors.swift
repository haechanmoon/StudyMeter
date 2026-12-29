import AppKit
import IOKit.pwr_mgt
import AVFoundation
import Vision

enum ImageReader {
    /// 얼굴이나 상반신이 보이는지. 고개를 숙이면 얼굴이 안 잡힐 수 있어 둘 다 본다.
    static func hasPerson(_ handler: VNImageRequestHandler) throws -> Bool {
        let face = VNDetectFaceRectanglesRequest()
        let body = VNDetectHumanRectanglesRequest()
        try handler.perform([face, body])
        let faceFound = (face.results ?? []).contains { $0.confidence > 0.5 }
        let bodyFound = (body.results ?? []).contains { $0.confidence > 0.5 }
        return faceFound || bodyFound
    }
}

/// A visible playing video can hold Chrome's display awake without any
/// keyboard input. This is a browser-process hint, never proof of a specific
/// video. Only use it after a normal study tab at the academy was identified.
enum LecturePlayback {
    static func continues(_ source: Reading?, sites: SiteRules, cameraEnabled: Bool,
                          hasVideo: () -> Bool) -> Bool {
        guard !cameraEnabled, let row = source?.row, row.category == .study,
              Classifier.isChrome(row.app), SiteRules.isUricpa(row.title),
              sites.category(for: row.title) == .study else { return false }
        return hasVideo()
    }

    static func isVideo(_ assertion: [String: Any]) -> Bool {
        guard let type = assertion["AssertType"] as? String,
              type == "PreventUserIdleDisplaySleep" || type == "NoDisplaySleepAssertion",
              assertion["AssertName"] as? String == "Video Wake Lock",
              let level = assertion["AssertLevel"] as? NSNumber else { return false }
        return level.uint32Value == kIOPMAssertionLevelOn
    }

    static func playing(in pid: pid_t) -> Bool {
        var snapshot: Unmanaged<CFDictionary>?
        guard IOPMCopyAssertionsByProcess(&snapshot) == kIOReturnSuccess,
              let processes = snapshot?.takeRetainedValue() as NSDictionary?,
              let chrome = processes[NSNumber(value: pid)] as? [[String: Any]] else { return false }
        return chrome.contains(where: isVideo)
    }
}

enum InputActivity {
    static func idleSeconds() -> Double {
        CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: CGEventType(rawValue: ~0)!)
    }

    static func isLocked() -> Bool {
        let session = CGSessionCopyCurrentDictionary() as? [String: Any]
        return session?["CGSSessionScreenIsLocked"] as? Bool ?? false
    }
}

// Read-only Apple Events for window 1's active tab. URLs and identifiers
// are used only for validation and never leave the sensor.
enum ChromeSensor {
    enum Result: Equatable { case host(String), conversation(String, String), denied, unsupported, unavailable, privateTab }
    typealias TitleFilter = @Sendable (String) -> Bool
    private typealias Descriptor = NSAppleEventDescriptor
    private static let chrome = "com.google.Chrome"

    static func read(shouldReadTitle: TitleFilter? = nil) async -> Result {
        guard let app = NSWorkspace.shared.frontmostApplication, app.bundleIdentifier == chrome else { return .unavailable }
        let pid = app.processIdentifier
        let result = await Task.detached(priority: .utility) { query(pid, shouldReadTitle: shouldReadTitle) }.value
        guard NSWorkspace.shared.frontmostApplication?.processIdentifier == pid, !InputActivity.isLocked() else { return .unavailable }
        return result
    }

    private static func query(_ pid: pid_t, shouldReadTitle: TitleFilter?) -> Result {
        resolve(shouldReadTitle: shouldReadTitle) { spec in
            guard NSWorkspace.shared.frontmostApplication?.processIdentifier == pid, !InputActivity.isLocked() else {
                throw CancellationError()
            }
            let event = Descriptor(eventClass: AEEventClass(kAECoreSuite), eventID: AEEventID(kAEGetData),
                targetDescriptor: Descriptor(processIdentifier: pid), returnID: AEReturnID(kAutoGenerateReturnID),
                transactionID: AETransactionID(kAnyTransactionID))
            event.setParam(spec, forKeyword: keyDirectObject)
            let reply = try event.sendEvent(options: [.waitForReply, .canInteract], timeout: 3)
            if let error = reply.paramDescriptor(forKeyword: keyErrorNumber)?.int32Value, error != 0 {
                throw NSError(domain: NSOSStatusErrorDomain, code: Int(error))
            }
            return reply.paramDescriptor(forKeyword: keyDirectObject)?.stringValue
        }
    }

    private static func isConversation(_ address: String, host: String) -> Bool {
        guard ["chatgpt.com", "www.chatgpt.com", "chat.openai.com", "www.chat.openai.com"].contains(host),
              let parts = URLComponents(string: address), parts.scheme?.lowercased() == "https",
              parts.encodedHost?.lowercased() == host, parts.port == nil || parts.port == 443 else { return false }
        // Match the encoded path so a query, fragment or escaped slash cannot create a route.
        let route = #"^/(?:g/g-[A-Za-z0-9][A-Za-z0-9_-]*/)?c/[A-Za-z0-9][A-Za-z0-9_-]*/?$"#
        return parts.percentEncodedPath.range(of: route, options: .regularExpression) != nil
    }

    static func resolve(shouldReadTitle: TitleFilter? = nil, get: (NSAppleEventDescriptor) throws -> String?) -> Result {
        let window = Descriptor.record()
        window.setDescriptor(Descriptor(typeCode: 0x6377696e), forKeyword: UInt32(keyAEDesiredClass))
        window.setDescriptor(Descriptor(enumCode: UInt32(formAbsolutePosition)), forKeyword: UInt32(keyAEKeyForm))
        window.setDescriptor(Descriptor(int32: 1), forKeyword: UInt32(keyAEKeyData))
        window.setDescriptor(Descriptor.null(), forKeyword: UInt32(keyAEContainer))
        guard let front = window.coerce(toDescriptorType: typeObjectSpecifier) else { return .unavailable }
        func property(_ code: OSType, of object: Descriptor) -> Descriptor? {
            let spec = Descriptor.record()
            spec.setDescriptor(Descriptor(typeCode: typeProperty), forKeyword: UInt32(keyAEDesiredClass))
            spec.setDescriptor(Descriptor(enumCode: UInt32(formPropertyID)), forKeyword: UInt32(keyAEKeyForm))
            spec.setDescriptor(Descriptor(typeCode: code), forKeyword: UInt32(keyAEKeyData))
            spec.setDescriptor(object, forKeyword: UInt32(keyAEContainer))
            return spec.coerce(toDescriptorType: typeObjectSpecifier)
        }
        // Chrome's scripting.sdef exposes window.mode, active tab and URL.
        guard let mode = property(0x6d6f6465, of: front), // mode
              let tab = property(0x61635461, of: front), // acTa
              let url = property(0x55524c20, of: tab) else { return .unavailable } // URL␠
        do {
            guard let kind = try get(mode) else { return .unavailable }
            if kind != "normal" { return .privateTab }
            guard let address = try get(url) else { return .unavailable }
            guard let host = SiteRules.host(address) else { return .unsupported }
            // A switch to another window mid-read must not persist a private tab.
            guard try get(mode) == "normal" else { return .privateTab }
            guard let shouldReadTitle, isConversation(address, host: host), shouldReadTitle(host),
                  let windowID = property(0x49442020, of: front), // ID␠␠
                  let tabID = property(0x49442020, of: tab),
                  let title = property(0x706e616d, of: tab), // pnam
                  let windowKey = try get(windowID), !windowKey.isEmpty,
                  let tabKey = try get(tabID), !tabKey.isEmpty else { return .host(host) }

            // Each Apple Event resolves the front tab anew. Check both identity
            // and navigation, including switches between tabs on the same URL.
            guard try get(url) == address else { return .unavailable }
            guard try get(mode) == "normal" else { return .privateTab }
            let name = try get(title)
            guard try get(mode) == "normal" else { return .privateTab }
            guard try get(windowID) == windowKey, try get(tabID) == tabKey,
                  try get(url) == address else { return .unavailable }
            guard let name, !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
                  name != address else { return .host(host) }
            return .conversation(host, name)
        } catch {
            return (error as NSError).code == -1743 ? .denied : .unavailable
        }
    }
}
