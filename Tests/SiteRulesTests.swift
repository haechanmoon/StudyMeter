import Foundation

func testSiteRules() {
    let rules = SiteRules.standard
    check("Chrome URL keeps only the domain",
          SiteRules.host(" HTTPS://WWW.CodeTree.AI:443/path?q=private#fragment ") == "www.codetree.ai")
    check("Bare domain with port and route", SiteRules.host("example.com:8080/start/#today") == "example.com")
    check("Pasted URL with another URL in query",
          SiteRules.host("acmicpc.net/?url=https://youtube.com") == "acmicpc.net")
    check("Trailing DNS dot normalized", SiteRules.host("https://github.com./org/repo") == "github.com")
    check("No invalid rule input", [
        "", ".com", "com", "*.github.com", "some domain.com", "https://", "foo..bar", "github.com..",
        "-x.com", "foo-.com", "google_chrome.com", "127.0.0.1", "ftp://github.com", "file:///github.com",
        "chrome://newtab/", "data:text/html,code", "javascript:alert(1)", "https://github.com:70000",
        "http://user:pass@github.com/", "https://codetree.ai@acmicpc.net", "me@example.com",
        "https://git%68ub.com", "https://github.com:", "https://github.com\\@youtube.com"
    ].allSatisfy { SiteRules.host($0) == nil })
    check("Standard domain rules are normalized", (rules.study + rules.excluded).allSatisfy { SiteRules.host($0) == $0 })
    check("Study pages", [
        "codetree.ai", "https://www.codetree.ai/ko/trails", "www.acmicpc.net", "solved.ac",
        "school.programmers.co.kr", "leetcode.com",
        "chatgpt.com", "https://chatgpt.com/c/example", "chat.openai.com", "toss.tech", "www.inflearn.com", "docs.oracle.com", "docs.spring.io", "github.com",
        "techcourse.woowahan.com", "learn.woowacourse.io"
    ].allSatisfy { rules.category(for: $0) == .study })
    check("Study keywords in excluded URLs never count", [
        "https://www.youtube.com/watch?v=java", "music.youtube.com", "youtu.be", "youtube-nocookie.com",
        "app.slack.com", "java.slack.com", "slack.com", "instagram.com", "www.netflix.com", "discord.com"
    ].allSatisfy { rules.category(for: $0) == .distract })
    check("Host boundaries and unrelated sites", [
        "other.vercel.app", "notcodetree.ai", "youtube.com.example.org", "notgithub.com", "blog.example/?q=github.com",
        "https://example.org/youtube.com", "chatgpt.com.example.org", "notchatgpt.com", "openai.com", "google.com", "chrome://settings", ""
    ].allSatisfy { rules.category(for: $0) == nil })
    let custom = SiteRules(study: ["example.com", "java.youtube.com"], excluded: ["break.example.com", "youtube.com"])
    check("Exclusion wins even when the study rule is more specific",
          custom.category(for: "break.example.com") == .distract &&
          custom.category(for: "java.youtube.com") == .distract &&
          custom.category(for: "read.example.com") == .study)
    check("Excluded native apps, exact matches only",
          ["Slack", "슬랙", "YouTube", "youtube music", "Discord", "카카오톡", "KakaoTalk"].allSatisfy(SiteRules.isExcludedApp) &&
          !SiteRules.isExcludedApp("Google Chrome") && !SiteRules.isExcludedApp("Slack tutorial"))
    check("Site rules persist", (try? JSONDecoder().decode(SiteRules.self, from: JSONEncoder().encode(custom))) == custom)
    testUricpaRules()
    testQuickRegistration()
}

private func testUricpaRules() {
    check("Uricpa and its lecture subdomains count on new installs",
          ["uricpa.com", "https://WWW.URICPA.COM/lecture", "player.video.uricpa.com."].allSatisfy {
              SiteRules.isUricpa($0) && Classifier.chrome($0, sites: .standard).0 == .study
          })
    check("Uricpa matches only host boundaries, never other sites or URL parameters",
          ["noturicpa.com", "uricpa.com.example.org", "example.org/?next=uricpa.com",
           "https://uricpa.com@example.org/"].allSatisfy {
              !SiteRules.isUricpa($0) && Classifier.chrome($0, sites: .standard).0 == .unclear
          })
    let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    defer { try? FileManager.default.removeItem(at: folder) }
    let store = Store(folder: folder)
    do {
        try store.write(["study": ["example.org"], "excluded": ["rest.uricpa.com"]], to: store.sitesURL)
        var upgraded = try store.loadSites()
        check("Upgrade adds only Uricpa and respects excluded subdomains",
              upgraded.study == ["example.org", "uricpa.com"] && upgraded.excluded == ["rest.uricpa.com"] &&
              upgraded.category(for: "video.uricpa.com") == .study &&
              upgraded.category(for: "a.rest.uricpa.com") == .distract)
        upgraded.study.removeAll { $0 == "uricpa.com" }
        try store.saveSites(upgraded)
        let reloaded = try store.loadSites()
        check("Removing the new default survives future launches",
              reloaded == upgraded && reloaded.category(for: "player.uricpa.com") == nil)
        try store.write(["study": ["example.org"], "excluded": ["uricpa.com"]], to: store.sitesURL)
        let excluded = try store.loadSites()
        check("Earlier Uricpa exclusions survive upgrade",
              excluded.study == ["example.org"] && excluded.category(for: "www.uricpa.com") == .distract)
        try store.write(["study": ["uricpa.com"], "excluded": []], to: store.sitesURL)
        check("Earlier Uricpa study rules are never duplicated", try store.loadSites().study == ["uricpa.com"])
    } catch { check("Unexpected Uricpa migration error \(error)", false) }
}

private func testQuickRegistration() {
    let rules = SiteRules.standard
    let host = "guides.example.org"
    let item = Activity(app: "Google Chrome", title: host, category: .unclear, minutes: 2)
    let invalid = [
        Activity(app: "Chrome", title: "", category: .unclear, minutes: 1),
        Activity(app: "Chrome", title: "https://example.org/private", category: .unclear, minutes: 1),
        Activity(app: "Notes", title: host, category: .unclear, minutes: 1),
        Activity(app: "Chrome", title: host, category: .study, minutes: 1),
        Activity(app: "Chrome", title: "m.youtube.com", category: .unclear, minutes: 1),
        Activity(app: "Chrome", title: "docs.github.com", category: .unclear, minutes: 1)
    ]
    check("Quick registration only for unregistered, readable Chrome hosts",
          rules.unregisteredHost(for: item) == host &&
          invalid.allSatisfy { rules.unregisteredHost(for: $0) == nil })
    let child = SiteRules(study: ["api.guides.example.org"], excluded: [])
    check("New exclusion cannot hide a study subdomain",
          (try? child.registering(item, as: .distract)) == nil)
    check("No away or unclear rule", (try? rules.registering(item, as: .unclear)) == nil &&
          (try? rules.registering(item, as: .away)) == nil)

    let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    defer { try? FileManager.default.removeItem(at: folder) }
    let store = Store(folder: folder)
    let day = "2026-12-07", otherDay = "2026-12-06"
    let data = [host, host, host, "other.example.org", host].enumerated().map { index, domain in
        MinuteRecord(time: MinuteRecord.timeText(550+index), category: index == 2 ? .distract : .unclear,
                     app: index == 4 ? "Notes" : "Google Chrome", title: domain, reason: "sample")
    }
    do {
        try store.save(data, day: day)
        try store.save(data, day: otherDay)
        let once = try store.correctActivity(item, on: day, to: .distract, rememberSite: false)
        let oneDay = try store.load(day: day)
        check("One-day exclusion leaves future classification untouched",
              once == nil && !FileManager.default.fileExists(atPath: store.sitesURL.path) &&
              oneDay.prefix(2).allSatisfy { $0.category == .distract } && oneDay.dropFirst(2) == data.dropFirst(2))
        try store.save(data, day: day)
        let updated = try store.correctActivity(item, on: day, to: .study, rememberSite: true)
        let stored = try store.loadSites()
        let result = try store.load(day: day), prior = try store.load(day: otherDay)
        check("Quick study edits only the matching unclassified minutes on the selected day",
              result.prefix(2).allSatisfy { $0.category == .study && $0.reason == "직접 고침" } &&
              result.dropFirst(2) == data.dropFirst(2) && prior == data)
        check("New rule survives reload and respects host boundaries",
              updated == stored && stored.study == [host] + rules.study && stored.excluded == rules.excluded &&
              Classifier.chrome(host, sites: stored).0 == .study &&
              Classifier.chrome("api." + host, sites: stored).0 == .study &&
              Classifier.chrome("example.org", sites: stored).0 == .unclear &&
              Classifier.chrome("other.example.org", sites: stored).0 == .unclear)
        let stale = try? store.correctActivity(item, on: otherDay, to: .distract, rememberSite: true)
        let unmodified = try store.load(day: otherDay)
        check("Stale registration cannot overwrite an existing rule", stale == nil && unmodified == data)
        try store.saveSites(rules)
        let excluded = try store.correctActivity(item, on: otherDay, to: .distract, rememberSite: true)
        let reloaded = try store.loadSites()
        check("Exclusion saved for future Chrome samples", excluded == reloaded && reloaded.study == rules.study &&
              reloaded.excluded == [host] + rules.excluded && Classifier.chrome(host, sites: reloaded).0 == .distract)
        try store.save(data, day: day)
        try Data("broken".utf8).write(to: store.sitesURL)
        let failed = try? store.correctActivity(item, on: day, to: .study, rememberSite: true)
        let safe = try store.load(day: day), broken = try Data(contentsOf: store.sitesURL)
        check("Unreadable site rules keep both files untouched", failed == nil && safe == data && broken == Data("broken".utf8))
    } catch { check("Unexpected site registration error \(error)", false) }
}
