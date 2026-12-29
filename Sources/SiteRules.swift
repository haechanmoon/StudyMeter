import Foundation

/// Chrome의 현재 사이트만 판정한다. 경로, 검색어, 페이지 제목은 규칙으로 쓰지 않는다.
struct SiteRules: Codable, Equatable {
    var study: [String]
    var excluded: [String]
    private(set) var defaultsVersion = 1

    static let uricpaDomain = "uricpa.com"

    static let standard = SiteRules(
        study: [
            "codetree.ai", "acmicpc.net", "solved.ac", "programmers.co.kr", "leetcode.com",
            "chatgpt.com", "chat.openai.com", "toss.tech", "inflearn.com", uricpaDomain,
            "docs.oracle.com", "dev.java", "openjdk.org", "spring.io", "github.com",
            "woowacourse.io", "woowacourse.github.io", "techcourse.woowahan.com"
        ],
        excluded: [
            "youtube.com", "youtu.be", "youtube-nocookie.com", "slack.com",
            "open.kakao.com",
            "discord.com", "discord.gg", "instagram.com", "netflix.com", "tiktok.com",
            "twitch.tv", "chzzk.naver.com", "reddit.com", "facebook.com", "x.com",
            "twitter.com", "comic.naver.com", "webtoons.com", "coupang.com", "tving.com"
        ]
    )

    /// 설정에 붙여넣은 주소와 Chrome이 돌려준 주소에 같은 기준을 적용한다.
    static func host(_ input: String) -> String? {
        let value = input.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !value.isEmpty, !value.contains("\\"), value.rangeOfCharacter(from: .controlCharacters) == nil else { return nil }
        let prefix = value.prefix(8).lowercased()
        let address = prefix.hasPrefix("https://") || prefix.hasPrefix("http://") ? value : "https://" + value
        guard let parts = URLComponents(string: address), let scheme = parts.scheme,
              parts.user == nil, parts.password == nil, var domain = parts.encodedHost?.lowercased() else { return nil }
        let authority = address.dropFirst(scheme.count + 3).prefix { !"/?#".contains($0) }
        if authority.contains(":") {
            guard let port = parts.port, (1...65535).contains(port) else { return nil }
        }
        if domain.hasSuffix(".") { domain.removeLast() }
        let labels = domain.split(separator: ".", omittingEmptySubsequences: false)
        guard domain.utf8.count <= 253, labels.count >= 2,
              let suffix = labels.last, suffix.contains(where: { $0.isLetter }),
              labels.allSatisfy({ label in
                  (1...63).contains(label.utf8.count) && label.first != "-" && label.last != "-" &&
                  label.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-") }
              }) else { return nil }
        return domain
    }

    private static func matches(_ domain: String, root: String) -> Bool {
        domain == root || domain.hasSuffix("." + root)
    }

    static func isUricpa(_ input: String) -> Bool {
        guard let domain = host(input) else { return false }
        return matches(domain, root: uricpaDomain)
    }

    func category(for host: String) -> Category? {
        guard let domain = Self.host(host) else { return nil }
        func matches(_ rule: String) -> Bool {
            Self.matches(domain, root: rule.lowercased())
        }
        if excluded.contains(where: matches) { return .distract }
        if study.contains(where: matches) { return .study }
        return nil
    }

    /// Only offer registration for a captured Chrome host, never a window title,
    /// private tab, or a historical row that already has a rule today.
    func unregisteredHost(for item: Activity) -> String? {
        guard item.category == .unclear, Classifier.isChrome(item.app),
              let host = Self.host(item.title), host == item.title,
              category(for: host) == nil else { return nil }
        return host
    }

    func registering(_ item: Activity, as category: Category) throws -> SiteRules {
        guard let host = unregisteredHost(for: item), category == .study || category == .distract else {
            throw SiteRegistrationError.unavailable
        }
        var updated = self
        if category == .study {
            updated.study.insert(host, at: 0)
        } else {
            // An exclusion on a parent would silently override existing study sites.
            guard !study.contains(where: { $0.lowercased().hasSuffix("." + host) }) else {
                throw SiteRegistrationError.studySubdomain
            }
            updated.excluded.insert(host, at: 0)
        }
        return updated
    }

    static func isExcludedApp(_ app: String) -> Bool {
        let name = app.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return ["slack", "슬랙", "youtube", "유튜브", "youtube music", "유튜브 뮤직",
                "kakaotalk", "카카오톡", "discord", "디스코드", "messages", "메시지",
                "netflix", "넷플릭스", "instagram", "인스타그램", "tv", "steam"].contains(name)
    }
}

extension SiteRules {
    // Upgrade old sites.json in memory. The next save records the version,
    // including when the user removes this default in the site editor.
    init(from decoder: Decoder) throws {
        let data = try decoder.container(keyedBy: CodingKeys.self)
        self.init(study: try data.decode([String].self, forKey: .study),
                  excluded: try data.decode([String].self, forKey: .excluded))
        let previous = try data.decodeIfPresent(Int.self, forKey: .defaultsVersion) ?? 0
        if previous < 1 && category(for: Self.uricpaDomain) == nil {
            study.append(Self.uricpaDomain)
        }
        defaultsVersion = max(defaultsVersion, previous)
    }
}

enum SiteRegistrationError: LocalizedError {
    case unavailable, studySubdomain, restoreFailed

    var errorDescription: String? {
        switch self {
        case .unavailable: return "분류가 바뀌었어요. 목록에서 다시 확인해 주세요."
        case .studySubdomain: return "하위 사이트가 공부로 등록돼 있어요. 이 날짜만 제외하려면 체크를 풀어 주세요."
        case .restoreFailed: return "수정을 마치지 못했어요. 선택한 날짜의 기록과 사이트 설정을 확인해 주세요."
        }
    }
}

extension Store {
    /// The activity list groups by source and category. Re-read before committing
    /// so a sample received while the popover was open isn't lost.
    func correctActivity(_ item: Activity, on day: String, to category: Category,
                         rememberSite: Bool) throws -> SiteRules? {
        let original = try load(day: day)
        var records = original
        for i in records.indices where records[i].category == item.category &&
            records[i].app == item.app && records[i].title == item.title {
            records[i].category = category
            records[i].reason = "직접 고침"
        }
        guard records != original else { throw SiteRegistrationError.unavailable }
        let updated = rememberSite ? try loadSites().registering(item, as: category) : nil
        try save(records, day: day)
        if let updated {
            do { try saveSites(updated) }
            catch {
                do { try save(original, day: day) }
                catch { throw SiteRegistrationError.restoreFailed }
                throw error
            }
        }
        return updated
    }
}
