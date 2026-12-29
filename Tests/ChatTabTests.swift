import AppKit

func testChatTabs() {
    enum Change { case navigateBeforeTitle, navigate, tab, window, incognito, deny }
    let chat = "https://chatgpt.com/c/abc-123?query=private#anchor"
    let name = "  그래프 탐색 연습 - ChatGPT  "

    func sample(_ address: String, filter: ChromeSensor.TitleFilter? = { _ in true },
                mode: String = "normal", title: String? = "연습", change: Change? = nil)
                -> (result: ChromeSensor.Result, reads: Int, titles: Int) {
        var reads = 0, titles = 0, urls = 0
        let result = ChromeSensor.resolve(shouldReadTitle: filter) { query in
            reads += 1
            let parent = query.forKeyword(UInt32(keyAEContainer))
            let isTab = parent?.forKeyword(UInt32(keyAEKeyData))?.typeCodeValue == 0x61635461
            switch query.forKeyword(UInt32(keyAEKeyData))?.typeCodeValue {
            case 0x6d6f6465:
                return change == .incognito && titles > 0 ? "incognito" : mode
            case 0x55524c20:
                urls += 1
                if (change == .navigateBeforeTitle && urls > 1) || (change == .navigate && titles > 0) {
                    return "https://chatgpt.com/c/another"
                }
                return address
            case 0x49442020:
                if isTab { return change == .tab && titles > 0 ? "22" : "21" }
                return change == .window && titles > 0 ? "12" : "11"
            case 0x706e616d:
                titles += 1
                let window = parent?.forKeyword(UInt32(keyAEContainer))
                check("Title belongs to the active tab in window one", isTab &&
                      window?.forKeyword(UInt32(keyAEDesiredClass))?.typeCodeValue == 0x6377696e &&
                      window?.forKeyword(UInt32(keyAEKeyData))?.int32Value == 1)
                if change == .deny { throw NSError(domain: NSOSStatusErrorDomain, code: -1743) }
                return title
            default:
                check("No other Chrome properties queried", false)
                return nil
            }
        }
        return (result, reads, titles)
    }

    let normal = sample(chat, filter: { $0 == "chatgpt.com" }, title: name)
    check("Study filter receives the host and the sensor returns just host and raw title",
          normal.result == .conversation("chatgpt.com", name) && normal.titles == 1)
    check("ChatGPT project and legacy conversations", [
        "https://www.chatgpt.com/g/g-p-abc-123/c/test-123/",
        "https://chat.openai.com/c/test_123",
        "https://www.chat.openai.com/c/test-123"
    ].allSatisfy { sample($0).result == .conversation(SiteRules.host($0)!, "연습") })
    let disabled = sample(chat, filter: nil)
    let excluded = sample(chat, filter: { _ in false })
    check("Host-only reads by default and for excluded hosts",
          disabled.result == .host("chatgpt.com") && disabled.reads == 3 &&
          excluded.result == .host("chatgpt.com") && excluded.reads == 3)
    check("No title or identifier reads outside ChatGPT conversations", [
        "https://github.com/c/abc", "https://chatgpt.com.example.org/c/abc", "https://foo.chatgpt.com/c/abc",
        "https://chatgpt.com/?q=/c/abc", "https://chatgpt.com/#/c/abc", "https://chatgpt.com/share/abc",
        "https://chatgpt.com/c/", "https://chatgpt.com/c/abc/more", "https://chatgpt.com/c/a%2Fb",
        "https://chatgpt.com/g/g-abc", "https://chatgpt.com/g/not-a-gpt/c/abc",
        "http://chatgpt.com/c/abc", "https://chatgpt.com:8443/c/abc"
    ].allSatisfy { address in
        let reading = sample(address)
        return reading.result == .host(SiteRules.host(address)!) && reading.reads == 3
    })
    check("Private and guest windows skip even the URL", ["incognito", "guest"].allSatisfy {
        let reading = sample(chat, mode: $0)
        return reading.result == .privateTab && reading.reads == 1
    })
    let moved = sample(chat, change: .navigateBeforeTitle)
    check("Navigation before title skips title", moved.result == .unavailable && moved.titles == 0)
    check("Window, active tab or conversation changes discard title",
          [Change.window, .tab, .navigate].allSatisfy { sample(chat, change: $0).result == .unavailable })
    check("A private window switch discards the sample", sample(chat, change: .incognito).result == .privateTab)
    check("Missing title or URL placeholder keeps only the host",
          [nil, "  ", chat].allSatisfy { sample(chat, title: $0).result == .host("chatgpt.com") })
    check("Permission denial during title access is reported", sample(chat, change: .deny).result == .denied)
}
