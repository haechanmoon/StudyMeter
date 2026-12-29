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

// A reported run must fit within the confirmed minutes for the study day.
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
    var sparse: Bool? = nil

    // This is a local display offset only. It never changes the timestamp,
    // server snapshot, study ledger, or tier used for the next update.
    private(set) var displayAdvance = 0
    private enum CodingKeys: String, CodingKey {
        case id, name, minutes, state, updatedAt, runMinutes, weekMinutes, tierUnits, sparse
    }

    var studying: Bool { state == "study" }

    // A run can be shorter than the daily total.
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
        // A second render of a display row must start from the same checkpoint.
        let confirmed = minutes.map { $0 - displayAdvance }
        let week = weekMinutes.map { $0 - displayAdvance }
        let run = runMinutes.map { $0 - displayAdvance }
        result.displayAdvance = 0
        guard ["study", "rest", "offline"].contains(state), let updatedAt else {
            result.state = "private"
            result.minutes = nil
            result.runMinutes = nil
            result.weekMinutes = nil
            result.tierUnits = nil
            result.updatedAt = nil
            return result
        }
        let age = now.timeIntervalSince(updatedAt)
        if age >= (sparse == true ? 360 : 180) { result.state = "offline" }
        result.minutes = confirmed
        result.weekMinutes = validWeek(week, today: confirmed)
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
        result.runMinutes = validRun(run, total: confirmed, studying: result.studying)
        // Only opt-in active peers can advance locally. Freeze after one
        // checkpoint interval and fall back to confirmed time on expiry.
        if sparse == true, result.studying, age >= 60, let total = confirmed, (0..<1440).contains(total) {
            let advance = min(Int(age / 60), 5, 1440 - total, 10080 - (result.weekMinutes ?? 0))
            result.displayAdvance = advance
            result.minutes = total + advance
            result.weekMinutes = result.weekMinutes.map { $0 + advance }
            if let active = result.runMinutes {
                result.runMinutes = active + advance
            } else if (run ?? 0) == 0 && advance > 0 {
                result.runMinutes = advance
            }
        }
        return result
    }
}

struct StudyRoom: Decodable, Identifiable, Equatable {
    let id, name, owner: String
    let ids: [String]
    let allowInvites: Bool
    var code: String? = nil
    var expiresAt: Date? = nil
}

struct RoomPreview: Decodable, Equatable {
    let id, name, ownerName: String
    let count: Int
}

struct FriendSnapshot: Decodable {
    let name: String
    let sharing: Bool
    let code: String?
    let expiresAt: Date?
    var members: [FriendStatus]
    var partial: String? = nil
    var me: String? = nil
    var rooms: [StudyRoom]? = nil
    var createdRoom: String? = nil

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
            case "code": return "만료되었거나 사용할 수 없는 코드예요. 멤버에게 새 코드를 요청해 주세요."
            case "rate": return "코드를 여러 번 틀렸어요. 10분 뒤에 다시 시도해 주세요."
            case "name": return "닉네임은 공백을 제외하고 1~20자로 입력해 주세요."
            case "disabled": return "스터디방 연결을 다시 확인하고 있어요."
            case "roomName": return "방 이름은 1~24자로 입력해 주세요."
            case "room": return "참여 중인 방을 찾지 못했어요."
            case "member": return "이미 참여 중인 방이에요."
            case "owner": return "방장은 방을 나갈 수 없어요."
            case "full": return "정원이 가득 찬 방이에요."
            case "denied": return "이 작업을 할 수 있는 권한이 없어요."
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
