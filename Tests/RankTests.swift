import Foundation

func testRanks() {
    func member(_ id: String, _ minutes: Int, _ week: Int?, _ state: String = "rest") -> FriendStatus {
        FriendStatus(id:id, name:id, minutes:minutes, state:state, updatedAt:Date(),weekMinutes:week)
    }
    let me = member("가온", 250, 700)
    var peers = [member("지우",325,530,"offline"),member("수현",250,910,"study"),
                 member("초원",110,nil,"study"),member("나래",400,1510,"private"),member("서윤",0,0)]
    check("No friends keeps the original single invite action", StudyRank.list(.week,me:me,friends:[]).isEmpty)
    let day = StudyRank.list(.today,me:me,friends:peers)
    check("Descending active and offline totals include ties, true zero, omit private",
          day.map(\.rank) == [1,2,2,4,5,nil] && day.map(\.minutes) == [325,250,250,110,0,nil])
    let week = StudyRank.list(.week,me:me,friends:peers)
    check("Ranks change with period and missing totals remain unranked",
          week.map(\.rank) == [1,2,3,4,nil,nil] && week.map(\.minutes) == [910,700,530,0,nil,nil])
    check("Exactly one local row and its identity is stable",
          week.filter(\.isMe).count == 1 && day.first(where: \.isMe)?.id == week[1].id && week[1].isMe)
    check("Tie order does not depend on network ordering",
          StudyRank.list(.today,me:me,friends:peers.reversed()) == day)
    peers[2].minutes = 350
    let moved = StudyRank.list(.today,me:me,friends:peers)
    check("A time update reorders existing identities",
          moved.first?.id == day[3].id && moved[0].person.studying && moved[2].rank == 3)
    var history = StudyHistory()
    let key = "2026-12-30"
    history.set("2026-12-27",records:[record(501,.study),record(502,.study)])
    history.set("2026-12-28",records:[record(301,.study),record(302,.study)])
    history.set(key, records:[record(301,.study)])
    history.set("2026-12-31",records:[record(301,.study)])
    check("The weekly snapshot never includes previous or future days",history.weekTotal(through:key) == 3)
    history.set("2026-12-28",records:[record(301,.study)])
    check("A correction to a past day changes the published total",history.weekTotal(through:key) == 2)
    history.unreadable.insert("2026-12-29")
    check("An unreadable study day prevents ranking a partial week",history.weekTotal(through:key) == nil)
}
