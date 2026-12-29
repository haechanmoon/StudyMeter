import Foundation

enum InviteCode {
    static func normalized(_ text: String) -> String? {
        let raw = text.uppercased().filter { !$0.isWhitespace && $0 != "-" }
        return raw.count == 8 && raw.allSatisfy({ $0.isASCII && $0.isHexDigit }) ? raw : nil
    }
    static func display(_ raw: String) -> String {
        String(raw.prefix(4)) + "-" + raw.dropFirst(4)
    }
}

// A run is measured minutes from this day, never elapsed time since the last ping.
// Older clients publish totals only, which must not turn into a guessed run.
private func validRun(_ run: Int?, total: Int?, studying: Bool) -> Int? {
    guard studying, let run, let total, (1...1440).contains(run), run <= total else { return nil }
    return run
}

// Only rank an explicit total. A client that only knows today's minutes has
// not supplied a week, even if today happens to be Monday.
private func validWeek(_ week: Int?, today: Int?) -> Int? {
    guard let week, let today, (0...1440).contains(today),
          today <= week, week <= 7 * 1440 else { return nil }
    return week
}

// Credit is exchanged only in whole points, never raw activity milliseconds.
// Quantizing before equality checks avoids an update on every timer sample.
private func sharedTier(_ units: Int?) -> Int? {
    guard let units, (0...3_600_000_000_000).contains(units) else { return nil }
    return units / 360_000 * 360_000
}

struct FriendStatus: Decodable, Identifiable, Equatable {
    let id: String
    let name: String
    var minutes: Int?
    var state: String
    var updatedAt: Date?
    var runMinutes: Int? = nil
    var weekMinutes: Int? = nil
    var tierUnits: Int? = nil
    var studying: Bool { state == "study" }

    // Both totals and last sync time are independent of the current measured run.
    func rankStatus(showRun: Bool) -> String {
        guard studying else { return statusText }
        guard showRun, let value = validRun(runMinutes, total: minutes, studying: studying) else {
            return "공부 중"
        }
        return "\(value)분째 공부 중"
    }

    var statusText: String {
        switch state {
        case "study":
            if let run = validRun(runMinutes, total: minutes, studying: true) {
                return "\(Summary.durationText(run))째 공부 중"
            }
            return "공부 중"
        case "rest": return "쉬는 중"
        case "offline": return "오프라인"
        default: return "비공개"
        }
    }

    func visible(at now: Date) -> Self {
        var result = self
        guard ["study", "rest", "offline"].contains(state), let updatedAt else {
            result.state = "private"
            result.minutes = nil
            result.runMinutes = nil
            result.weekMinutes = nil
            result.tierUnits = nil
            result.updatedAt = nil
            return result
        }
        if now.timeIntervalSince(updatedAt) >= 180 { result.state = "offline" }
        result.weekMinutes = validWeek(weekMinutes, today: minutes)
        // The cumulative tier survives day and week boundaries, including offline.
        result.tierUnits = sharedTier(tierUnits)
        if StudyDay.key(updatedAt) != StudyDay.key(now) {
            result.state = "offline"
            result.minutes = 0
            // Keep yesterday's weekly total until the next Monday at 05:00 in Seoul.
            var calendar = StudyDay.seoul
            calendar.firstWeekday = 2
            let shift = TimeInterval(-StudyDay.startHour * 3600)
            let week = calendar.dateInterval(of: .weekOfYear, for: now.addingTimeInterval(shift))
            let sent = updatedAt.addingTimeInterval(shift)
            if week.map({ sent >= $0.start && sent < $0.end }) != true { result.weekMinutes = nil }
        }
        result.runMinutes = validRun(runMinutes, total: result.minutes, studying: result.studying)
        return result
    }
}

struct FriendSnapshot: Decodable {
    let name: String
    let sharing: Bool
    let code: String?
    let expiresAt: Date?
    let members: [FriendStatus]

    func visible(at now: Date) -> [FriendStatus] {
        members.map { $0.visible(at: now) }.sorted {
            if $0.studying != $1.studying { return $0.studying }
            if $0.name == $1.name { return $0.id < $1.id }
            return $0.name.localizedStandardCompare($1.name) == .orderedAscending
        }
    }

    struct Rejection: Decodable, LocalizedError {
        let error: String
        var errorDescription: String? {
            switch error {
            case "code": return "만료되었거나 사용할 수 없는 코드예요. 친구에게 새 코드를 요청해 주세요."
            case "rate": return "코드를 여러 번 틀렸어요. 10분 뒤에 다시 시도해 주세요."
            case "name": return "닉네임은 공백을 제외하고 1~20자로 입력해 주세요."
            case "disabled": return "친구 연결을 다시 확인하고 있어요."
            default: return "공부 시간과 날짜를 확인한 후 다시 시도해 주세요."
            }
        }
    }

    static func decode(_ data: Data) throws -> Self {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .secondsSince1970
        if let problem = try? decoder.decode(Rejection.self, from: data) { throw problem }
        return try decoder.decode(Self.self, from: data)
    }
}

/// Only these aggregates are shared after a confirmed friend connection.
struct SharedTime: Equatable {
    let day: String
    let minutes: Int
    let studying: Bool
    let runMinutes: Int?
    let weekMinutes: Int?
    let tierUnits: Int?

    init(day: String, minutes: Int, studying: Bool, runMinutes: Int? = nil, weekMinutes: Int? = nil,
         tierUnits: Int? = nil) {
        self.day = day
        self.minutes = minutes
        self.studying = studying
        self.runMinutes = validRun(runMinutes, total: minutes, studying: studying)
        self.weekMinutes = validWeek(weekMinutes, today: minutes)
        self.tierUnits = sharedTier(tierUnits)
    }

    var fields: [String: String] {
        var result = ["day": day, "minutes": String(minutes), "studying": String(studying)]
        if let runMinutes { result["runMinutes"] = String(runMinutes) }
        if let weekMinutes { result["weekMinutes"] = String(weekMinutes) }
        if let tierUnits { result["tierUnits"] = String(tierUnits) }
        return result
    }
}
