import Foundation

/// Local rules only. A display name can change or refer to several installed apps.
struct AppChoices: Codable, Equatable {
    fileprivate var choices: [String: Category] = [:]

    func category(for bundleID: String?, app: String) -> Category? {
        guard !choices.isEmpty, let key = Self.key(bundleID, app: app),
              let value = choices[key], value == .study || value == .distract else { return nil }
        return value
    }

    // Use the same restrictions as the OCR fallback. Never allow a rule to turn
    // an entire browser, a protected app or an existing built-in rule into study.
    private static func key(_ bundleID: String?, app: String) -> String? {
        guard let id = bundleID, id.utf8.count <= 255, id.contains("."),
              id.utf8.allSatisfy({ (48...57).contains($0) || (65...90).contains($0) ||
                                   (97...122).contains($0) || $0 == 45 || $0 == 46 }),
              Classifier.configuredApplication(app: app, bundleID: id, rules: .standard) == nil,
              WindowStudy.eligible(app: app, bundleID: id, classification: .unclear)
        else { return nil }
        let key = id.lowercased()
        let blocked = ["com.apple.terminal", "com.openai.chat", "com.openai.codex",
                       "com.operasoftware.", "com.vivaldi.", "com.naver.whale", "org.torproject.",
                       "com.duckduckgo.", "app.zen-browser.", "org.mozilla.nightly", "org.mozilla.librewolf",
                       "com.kagi.kagimacos", "com.sigmaos.", "ai.perplexity.comet", "com.microsoft.edge"]
        guard !blocked.contains(where: key.hasPrefix), !key.contains("browser"),
              !Classifier.containsApp(app, ["Safari", "Firefox", "Arc", "Dia", "Opera", "Vivaldi", "Brave",
                                           "Whale", "네이버 웨일", "Microsoft Edge", "Chromium"]) else { return nil }
        return key
    }

    /// Legacy records have no reliable app identity. Keep their one-day editor.
    static func identity(for item: Activity, in records: [MinuteRecord]) -> String? {
        guard item.category != .away, item.title.isEmpty, !item.app.isEmpty else { return nil }
        var identity: String?
        for row in records where row.app == item.app && row.title == item.title && row.category == item.category {
            guard let id = row.bundleID, identity == nil || identity == id else { return nil }
            identity = id
        }
        return key(identity, app: item.app)
    }
}

extension Store {
    var appChoicesURL: URL { folder.appendingPathComponent("app-choices.json") }

    func loadAppChoices() throws -> AppChoices {
        guard FileManager.default.fileExists(atPath: appChoicesURL.path) else { return AppChoices() }
        return try JSONDecoder().decode(AppChoices.self, from: Data(contentsOf: appChoicesURL))
    }

    /// Keep the day and the rule in sync if the second atomic write fails.
    /// Only a deliberate "미분류" reset removes an existing choice.
    func correctApplication(_ item: Activity, on day: String, to category: Category,
                            remember: Bool) throws -> AppChoices {
        let original = try load(day: day)
        var choices = try loadAppChoices()
        let rules = FileManager.default.fileExists(atPath: rulesURL.path) ? try loadRules() : .standard
        guard category != .away, let key = AppChoices.identity(for: item, in: original),
              Classifier.configuredApplication(app: item.app, bundleID: key, rules: rules) == nil
        else { throw SiteRegistrationError.unavailable }
        if remember {
            choices.choices[key] = category == .unclear ? nil : category
        }
        var updated = original
        if item.category != category {
            for i in updated.indices where updated[i].app == item.app && updated[i].title == item.title &&
                updated[i].category == item.category {
                updated[i].category = category
                updated[i].reason = "직접 고침"
            }
            try save(updated, day: day)
        }
        if remember {
            do { try write(choices, to: appChoicesURL) }
            catch {
                if original != updated {
                    do { try save(original, day: day) }
                    catch { throw SiteRegistrationError.restoreFailed }
                }
                throw error
            }
        }
        return choices
    }
}
