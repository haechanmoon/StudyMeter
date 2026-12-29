import Foundation

enum RankPeriod: String, CaseIterable, Identifiable {
    case today = "오늘"
    case week = "이번 주"
    var id: String { rawValue }
}

extension StudyHistory {
    /// Same day and flooring rules as the weekly report. Never share a partial file read.
    func weekTotal(through key: String) -> Int? {
        let week = week(containing:key, through:key)
        guard !week.keys.isEmpty, days[key] != nil,
              !week.keys.contains(where: { $0 <= key && unreadable.contains($0) }) else { return nil }
        return week.study
    }
}

struct StudyRank: Identifiable, Equatable {
    enum Identity: Hashable { case me, peer(String) }
    let id: Identity
    let person: FriendStatus
    let minutes: Int?
    var rank: Int?
    var isMe: Bool { id == .me }

    /// Competition ranking by displayed whole minutes. A missing value has no rank.
    static func list(_ period: RankPeriod, me: FriendStatus, friends: [FriendStatus]) -> [StudyRank] {
        guard !friends.isEmpty else { return [] }
        func row(_ member: FriendStatus, id: Identity) -> StudyRank {
            let total = period == .today ? member.minutes : member.weekMinutes
            return StudyRank(id:id,person:member,minutes:member.state == "private" ? nil : total)
        }
        var result = [row(me,id:.me)] + friends.map { row($0,id:.peer($0.id)) }
        result.sort {
            if $0.minutes != $1.minutes { return ($0.minutes ?? -1) > ($1.minutes ?? -1) }
            let order = $0.person.name.localizedStandardCompare($1.person.name)
            if order != .orderedSame { return order == .orderedAscending }
            if $0.isMe != $1.isMe { return $0.isMe }
            return $0.person.id < $1.person.id
        }
        var rank = 0, previous: Int?
        for i in result.indices {
            guard let value = result[i].minutes else { break }
            if previous != value { rank = i + 1; previous = value }
            result[i].rank = rank
        }
        return result
    }
}
