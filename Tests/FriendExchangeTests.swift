import Foundation

func testFriendExchange() {
    check("Invite pasted with spaces", InviteCode.normalized(" 8b23-160C \n") == "8B23160C")
    check("Invite formatting", InviteCode.display("1234ABCD") == "1234-ABCD")
    check("Invalid code rejected", InviteCode.normalized("FFFFGG12") == nil && InviteCode.normalized("1234") == nil)
    let now = ISO8601DateFormatter().date(from:"2026-12-28T09:00:00+09:00")!
    let visible = FriendStatus(id:"b",name:"다", minutes:45,state:"study",updatedAt:now)
    let hidden = FriendStatus(id:"a",name:"가", minutes:70,state:"private",updatedAt:now)
    let value = FriendSnapshot(name:"테스트",sharing:false,code:nil,expiresAt:nil,members:[hidden,visible])
    check("Active friend first",value.visible(at:now).first == visible)
    check("Private profile never shows time",hidden.visible(at:now).minutes == nil && hidden.visible(at:now).updatedAt == nil)
    check("Offline after three minutes",visible.visible(at:now.addingTimeInterval(181)).state == "offline")
    check("Offline keeps today total",visible.visible(at:now.addingTimeInterval(181)).minutes == 45)
    check("Total clears on rollover",visible.visible(at:now.addingTimeInterval(86400)).minutes == 0)
    check("Outbound aggregate only",SharedTime(day:"2026-12-28",minutes:45,studying:true).fields == ["day":"2026-12-28","minutes":"45","studying":"true"])
    let run = FriendStatus(id:"r",name:"나",minutes:134,state:"study",updatedAt:now,runMinutes:42)
    let fresh = run.visible(at:now.addingTimeInterval(179))
    check("Confirmed run, not wall time or total",fresh.runMinutes == 42 && fresh.minutes == 134 && fresh.statusText == "42분째 공부 중")
    check("Ranking shows activity alone by default", fresh.rankStatus(showRun:false) == "공부 중")
    check("Hover exposes the reported run", fresh.rankStatus(showRun:true) == "42분째 공부 중")
    var longRun = fresh
    longRun.runMinutes = 87
    longRun.weekMinutes = 814
    check("Hover always uses measured minutes even in weekly mode", longRun.rankStatus(showRun:true) == "87분째 공부 중")
    check("No estimated run for older clients", visible.rankStatus(showRun:true) == "공부 중")
    check("Personal local run needs no server timestamp",
          FriendStatus(id:"local", name:"나", minutes:134, state:"study", updatedAt:nil, runMinutes:7)
            .rankStatus(showRun:true) == "7분째 공부 중")
    let stale = run.visible(at:now.addingTimeInterval(180))
    check("Expired state has no pencil text", stale.rankStatus(showRun:true) == "오프라인")
    check("Expiry keeps only daily minutes",stale.state == "offline" && stale.runMinutes == nil && stale.minutes == 134)
    let reset = ISO8601DateFormatter().date(from:"2026-12-29T05:00:00+09:00")!
    var previous = run
    previous.updatedAt = reset.addingTimeInterval(-1)
    check("Seoul 05:00 ends run immediately", previous.visible(at:reset).runMinutes == nil && previous.visible(at:reset).minutes == 0)
    for state in ["rest", "private", "offline", "unknown"] {
        var inactive = run
        inactive.state = state
        check("No run for \(state)", inactive.visible(at:now).runMinutes == nil)
    }
    for number in [-1, 0, 135] {
        var invalid = run
        invalid.runMinutes = number
        check("No invalid run in rank label", invalid.rankStatus(showRun:true) == "공부 중")
        check("Invalid run \(number) hidden", invalid.visible(at:now).runMinutes == nil)
        check("Invalid run \(number) omitted", SharedTime(day:"2026-12-28",minutes:134,studying:true,runMinutes:number).fields["runMinutes"] == nil)
    }
    let reported = SharedTime(day:"2026-12-28",minutes:134,studying:true,runMinutes:42)
    check("Publish confirmed run only",reported.fields == ["day":"2026-12-28","minutes":"134","studying":"true","runMinutes":"42"])
    let rest = SharedTime(day:"2026-12-28",minutes:134,studying:false)
    check("Inactive run normalizes for de-duplication", SharedTime(day:rest.day,minutes:134,studying:false,runMinutes:42) == rest && rest.fields["runMinutes"] == nil)
    let response = """
        {"name":"나","sharing":true,"members":[
            {"id":"a","name":"가","minutes":134,"state":"study","updatedAt":\(now.timeIntervalSince1970),"runMinutes":42},
            {"id":"b","name":"나","minutes":134,"state":"study","updatedAt":\(now.timeIntervalSince1970)},
            {"id":"c","name":"다","minutes":134,"state":"study","updatedAt":\(now.timeIntervalSince1970),"runMinutes":null}
        ]}
        """
    let decoded = try? FriendSnapshot.decode(Data(response.utf8)).visible(at:now)
    check("Decode numeric, legacy and null runs",decoded?.count == 3 && decoded?.compactMap(\.runMinutes) == [42]
          && decoded?.filter { $0.statusText == "공부 중" }.count == 2)
    let body = #"{"members":[{"id":"a","name":"가","minutes":null,"state":"private","updatedAt":null}],"name":"나","sharing":false,"code":null,"expiresAt":null}"#
    check("Default private response",(try? FriendSnapshot.decode(Data(body.utf8)).sharing) == false)
    let credit = 25_200 * 360_000
    let tiers = """
        {"name":"나","sharing":true,"members":[
            {"id":"a","name":"가","minutes":134,"state":"study","updatedAt":\(now.timeIntervalSince1970),"tierUnits":\(credit)},
            {"id":"b","name":"나","minutes":134,"state":"study","updatedAt":\(now.timeIntervalSince1970),"tierUnits":0},
            {"id":"c","name":"다","minutes":134,"state":"study","updatedAt":\(now.timeIntervalSince1970)},
            {"id":"d","name":"라","minutes":null,"state":"private","updatedAt":null,"tierUnits":\(credit)}
        ]}
        """
    let profiles = try? FriendSnapshot.decode(Data(tiers.utf8))
    let members = profiles?.visible(at:now)
    check("Explicit tier data only for public members; zero and missing are distinct",
          members?.map(\.tierUnits) == [credit,0,nil,nil])
    check("Tier survives week, year and offline boundaries",
          profiles?.visible(at:now.addingTimeInterval(8 * 86400)).first?.tierUnits == credit)
    let total = SharedTime(day:rest.day, minutes:134, studying:false, tierUnits:credit)
    check("Only whole points shared regardless of fractional study credit",
          total.fields["tierUnits"] == String(credit) &&
          total == SharedTime(day:rest.day,minutes:134,studying:false,tierUnits:credit+359_999))
    for units in [-1, Int.max] {
        var invalid = visible
        invalid.tierUnits = units
        check("Invalid tier credit hidden and omitted",
              invalid.visible(at:now).tierUnits == nil &&
              SharedTime(day:rest.day,minutes:134,studying:false,tierUnits:units).fields["tierUnits"] == nil)
    }
    check("Reject expired code", (try? FriendSnapshot.decode(Data(#"{"error":"code"}"#.utf8))) == nil)
}

func testSparseFriends() {
    let dates = ISO8601DateFormatter()
    let time = dates.date(from:"2026-12-28T14:30:00+09:00")!
    let payload = """
    {"name":"나","sharing":true,"partial":"b","members":[
      {"id":"b","name":"친구","minutes":130,"weekMinutes":504,"runMinutes":7,
       "updatedAt":\(time.timeIntervalSince1970),"state":"study","sparse":true,"tierUnits":360000}
    ]}
    """
    guard let snapshot = try? FriendSnapshot.decode(Data(payload.utf8)), let active = snapshot.members.first else {
        check("Decode sparse snapshot",false)
        return
    }
    func at(_ seconds: Double) -> Date { time.addingTimeInterval(seconds) }
    check("Decode targeted sparse member", snapshot.partial == "b" && active.sparse == true)
    check("No forward projection for clock skew or partial minutes", active.visible(at:at(-10)) == active &&
          active.visible(at:at(59.99)) == active)
    let two = active.visible(at:at(120))
    check("Render daily, weekly and run from one checkpoint", two.minutes == 132 && two.weekMinutes == 506 &&
          two.runMinutes == 9 && two.updatedAt == time && two.tierUnits == 360_000 && active.minutes == 130)
    check("Repeated renders never advance twice", two.visible(at:at(120)) == two &&
          two.visible(at:at(240)) == active.visible(at:at(240)))
    let end = two.visible(at:at(359))
    check("Five minute cap while waiting for the next checkpoint", end.studying && end.minutes == 135 &&
          end.weekMinutes == 509 && end.runMinutes == 12 && end.tierUnits == 360_000)
    let stale = end.visible(at:at(360))
    check("Recover confirmed totals after six minutes without a report", stale.state == "offline" &&
          stale.minutes == 130 && stale.weekMinutes == 504 && stale.runMinutes == nil)
    var peer = active
    peer.runMinutes = nil
    peer.weekMinutes = nil
    peer.minutes = 0
    check("New runs start locally at zero and never invent a week", peer.visible(at:time).runMinutes == nil &&
          peer.visible(at:at(60)).runMinutes == 1 && peer.visible(at:at(60)).weekMinutes == nil)
    peer.sparse = false
    check("Legacy sessions keep the old expiry and no projection", peer.visible(at:at(120)) == peer &&
          peer.visible(at:at(180)).state == "offline")
    for state in ["rest","offline","private"] {
        peer = active
        peer.state = state
        let seen = peer.visible(at:at(120))
        check("Never project a \(state) peer", seen.runMinutes == nil && seen.minutes == (state == "private" ? nil : 130) &&
              seen.weekMinutes == (state == "private" ? nil : 504))
    }
    peer = active
    peer.minutes = 1439
    peer.weekMinutes = 10079
    let limit = peer.visible(at:at(300))
    check("Projection respects day and week limits", limit.minutes == 1440 && limit.weekMinutes == 10080)
    for (day, expected) in [("2026-12-29",504), ("2027-01-04",nil)] {
        let boundary = dates.date(from:day + "T05:00:00+09:00")!
        peer = active
        peer.updatedAt = boundary.addingTimeInterval(-120)
        let row = peer.visible(at:boundary.addingTimeInterval(-1)).visible(at:boundary)
        check("No projection across 05:00 on \(day)", row.state == "offline" && row.minutes == 0 &&
              row.runMinutes == nil && row.weekMinutes == expected)
    }
}
