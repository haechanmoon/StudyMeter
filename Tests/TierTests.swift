import Foundation

func testTiers() {
    let p = StudyTier.perPoint
    func tier(_ points: Int) -> StudyTier { StudyTier(units: points * p) }
    let mon = "2026-12-28", sun = "2026-12-27"
    let full = 480 * 60_000
    check("Tier study milliseconds, 6min/point",
          StudyTier.credit(on: mon, studyMS: 6 * 60_000) == p &&
          StudyTier.credit(on: mon, studyMS: full - 1) == 80 * p - 1)
    check("Tier eight hour exact boundary, cap, free Sunday",
          StudyTier.credit(on: mon, studyMS: full) == 100 * p &&
          StudyTier.credit(on: mon, studyMS: full * 2) == 100 * p &&
          StudyTier.credit(on: sun, studyMS: full) == 0)
    check("Tier Bronze start, gauge rolls", tier(0).name == "Bronze V" && tier(100).remaining == 20
        && tier(100).percent == 83 && tier(120).name == "Bronze IV" && tier(120).progress == 0)
    check("Tier progression incl. no Gold I", tier(599).name == "Bronze I" && tier(600).name == "Silver V"
        && tier(2400).name == "Gold V" && tier(5999).name == "Gold II"
        && tier(6000).name == "Platinum V" && tier(13200).name == "Diamond V"
        && tier(22799).name == "Diamond I")
    check("Tier Master and Challenger LP", tier(22800).name == "Master 0 LP" && tier(25199).name == "Master 99 LP"
        && tier(25199).nextName == "Challenger" && tier(25200).name == "Challenger 100 LP"
        && tier(25792).name == "Challenger 124 LP" && tier(25792).remaining == 8)
    check("Tier never 100% before promotion", StudyTier(units: 600*p-1).percent == 99)
    var old = StudyHistory()
    var records = (300..<780).map { record($0, .study) }
    records.append(record(500, .study)) // duplicate minute
    records.append(record(780, .distract))
    let complete = DayMetrics(records)
    check("Tier duplicate and non-study records ignored", complete.studyMS == full)
    let end = StudyDay.move(mon, by: 292) // Saturday of week 42
    for offset in (0...299).reversed() {
        old.days[StudyDay.move(mon, by: offset)] = complete
    }
    let all = TierLedger(old, through: end)
    check("Tier backfill only through today, 42 weeks, chronological history", all.tier.points == 25200 &&
          all.promotions.map(\.index) == [1,2,3,4,5,6] && all.promotions.first?.day == "2027-01-02"
          && all.promotions.last?.day == end)
    let transferred = TierTransfer(day: StudyDay.move(mon, by: 1), adjustment: 1220*p)
    var single = StudyHistory()
    single.days[mon] = complete
    let carried = TierLedger(single, through: transferred.day, transfer: transferred)
    check("Transfer exact division, no fictitious past promotion", carried.tier.name == "Silver III"
          && carried.tier.progress == 0 && carried.tier.remaining == 360 && carried.promotions.isEmpty)
    check("Transfer never affects a different Mac", TierLedger(single, through: transferred.day).tier.points == 100)
    single.days[transferred.day] = complete
    check("Transfer counts the next study only once", TierLedger(single, through: transferred.day, transfer: transferred).tier.points == 1420)
    let continued = TierLedger(old, through:end, transfer:transferred)
    check("Transferred tiers start new history at next promotion", continued.promotions.first?.index == 2
          && continued.promotions.last?.index == 6)
    var tracker = PromotionTracker()
    let initial = TierLedger(old, through: StudyDay.move(end, by: -1))
    check("Tier historical startup silent", tracker.observe(initial) == nil && initial.tier.index == 5)
    let event = tracker.observe(all)
    check("Tier celebrate once", event == all.promotions.last && tracker.observe(all) == nil)
    old.days[end] = nil
    let corrected = TierLedger(old, through: end)
    check("Tier corrections rebuild dates, no duplicate celebration",
          corrected == initial && tracker.observe(corrected) == nil && tracker.observe(all) == nil)
    old.unreadable.insert(mon)
    check("Tier do not publish partial history", !TierLedger(old, through: end).complete)
    var fraction = StudyHistory()
    var slice = record(600, .study)
    slice.offsetMS = 0
    slice.durationMS = 30_000
    fraction.set(mon, records: [slice, record(601,.study),record(602,.study)])
    fraction.set("2026-12-29", records: [slice,record(601,.study),record(602,.study),record(603,.study)])
    check("Tier carries fractions across study days", TierLedger(fraction, through: "2026-12-29").tier.units == p)
}
