import Foundation

func testWeeklyExchange() {
    let parser = ISO8601DateFormatter()
    let seen = parser.date(from: "2026-12-31T23:00:00+09:00")!
    let reset = parser.date(from: "2027-01-04T05:00:00+09:00")!
    let active = FriendStatus(id:"x", name:"테스트", minutes:126, state:"study",
                              updatedAt:seen, runMinutes:33, weekMinutes:789)
    let overnight = active.visible(at:parser.date(from:"2027-01-01T05:00:00+09:00")!)
    check("Weekly total survives a day and year boundary but drops stale run",
          overnight.minutes == 0 && overnight.state == "offline" &&
          overnight.weekMinutes == 789 && overnight.runMinutes == nil)
    check("Sunday weekly total persists until Monday 04:59:59",
          active.visible(at:reset.addingTimeInterval(-1)).weekMinutes == 789)
    check("Previous week is unavailable from Monday 05:00",
          active.visible(at:reset).weekMinutes == nil)
    var row = active
    row.updatedAt = reset
    check("A new Monday measurement is visible", row.visible(at:reset).weekMinutes == 789)
    row.state = "private"
    check("No weekly total on a private profile", row.visible(at:reset).weekMinutes == nil)
    row.state = "study"
    row.updatedAt = nil
    check("A weekly snapshot without a timestamp is hidden", row.visible(at:reset).weekMinutes == nil)
    let payload = """
        {"name":"나","sharing":true,"members":[
            {"id":"a","name":"가","minutes":126,"state":"study","updatedAt":\(seen.timeIntervalSince1970),"weekMinutes":789},
            {"id":"b","name":"나","minutes":0,"state":"rest","updatedAt":\(seen.timeIntervalSince1970),"weekMinutes":0},
            {"id":"c","name":"다","minutes":126,"state":"rest","updatedAt":\(seen.timeIntervalSince1970)},
            {"id":"d","name":"라","minutes":126,"state":"offline","updatedAt":\(seen.timeIntervalSince1970),"weekMinutes":null}
        ]}
        """
    let members = try? FriendSnapshot.decode(Data(payload.utf8)).visible(at:seen)
    check("Decode weekly minutes, explicit zero, legacy and missing totals",
          members?.map(\.weekMinutes) == [789,0,nil,nil])
    for invalid in [-1, 0, 125, 10_081] {
        var bad = active
        bad.weekMinutes = invalid
        let outgoing = SharedTime(day:"2026-12-31", minutes:126, studying:false, weekMinutes:invalid)
        check("Discard invalid weekly total \(invalid) locally and on the wire",
              bad.visible(at:seen).weekMinutes == nil && outgoing.fields["weekMinutes"] == nil)
    }
    check("Zero and upper-bound weekly totals are sent without an active run",
          SharedTime(day:"2026-12-31", minutes:0, studying:false, weekMinutes:0).fields["weekMinutes"] == "0"
          && SharedTime(day:"2026-12-31", minutes:1440, studying:false, weekMinutes:10_080).fields["weekMinutes"] == "10080")
}
