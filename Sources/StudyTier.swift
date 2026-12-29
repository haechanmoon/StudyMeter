import Foundation

/// Credit is measured in study milliseconds. Never round individual sessions or days.
struct StudyTier: Equatable {
    static let perPoint = 360_000
    static let perLP = 24
    static let names = ["Bronze", "Silver", "Gold", "Platinum", "Diamond", "Master", "Challenger"]
    private static let divisions = ["V", "IV", "III", "II", "I"]
    static let thresholds = [0, 600, 2400, 6000, 13200, 22800, 25200]
    private static let steps = [120, 360, 900, 1440, 1920, 2400, perLP]

    let units: Int
    let index: Int

    init(units: Int) {
        let credit = max(0, units)
        self.units = credit
        index = Self.thresholds.lastIndex(where: { $0 <= credit / Self.perPoint }) ?? 0
    }

    var points: Int { units / Self.perPoint }
    private var step: Int { Self.steps[index] }
    private var base: Int { Self.thresholds[index] }
    private var division: Int { (points - base) / step }
    var grade: String { Self.names[index] }
    var name: String {
        if index >= 5 { return "\(grade) \((points - Self.thresholds[5]) / Self.perLP) LP" }
        return "\(grade) \(Self.divisions[division])"
    }
    private var inStep: Int { (units - base * Self.perPoint) % (step * Self.perPoint) }
    var progress: Double { Double(inStep) / Double(step * Self.perPoint) }
    var percent: Int { min(99, Int((progress * 100).rounded())) }
    var remaining: Int { step - inStep / Self.perPoint }
    var nextName: String {
        if index == 6 { return "다음 LP" }
        let next = StudyTier(units: (points + remaining) * Self.perPoint)
        return next.index >= 5 ? next.grade : next.name
    }
    var goal: String { "\(nextName)까지 \(remaining.formatted())점" }

    static func credit(on day: String, studyMS: Int) -> Int {
        guard studyMS > 0, StudyGoal.required(on: day) else { return 0 }
        return studyMS >= StudyGoal.minutes * 60_000 ? 100 * perPoint : studyMS
    }
}

struct TierPromotion: Equatable, Identifiable {
    let index: Int
    let day: String
    var id: Int { index }
    var name: String { StudyTier.names[index] }
    var points: Int { StudyTier.thresholds[index] }
}

/// Optional one-time carry-over. Kept in the local study folder only. Existing
/// study time stays reportable and is not awarded a second time at the transfer.
struct TierTransfer: Codable, Equatable {
    let day: String
    let adjustment: Int

    static func load(from store: Store) throws -> Self? {
        let url = store.folder.appendingPathComponent("tier-transfer.json")
        guard FileManager.default.fileExists(atPath: url.path) else { return nil }
        let transfer = try JSONDecoder().decode(Self.self, from: Data(contentsOf: url))
        guard let date = StudyCalendar.date(transfer.day),
              StudyDay.calendarKey(date, calendar: StudyDay.seoul) == transfer.day,
              (0...3_600_000_000_000).contains(transfer.adjustment)
        else { throw CocoaError(.fileReadCorruptFile) }
        return transfer
    }
}

/// Reconstruct promotion dates from the already validated local day totals, so
/// correcting a record also corrects history. No second copy of the activity log.
struct TierLedger: Equatable {
    var tier = StudyTier(units: 0)
    var promotions = [TierPromotion]()
    var complete = false
    var importedGrade: String?

    init() {}

    init(_ history: StudyHistory, through today: String, transfer: TierTransfer? = nil) {
        guard !history.unreadable.contains(where: { $0 <= today }) else { return }
        complete = true
        var earned = 0
        var days = Set(history.days.keys)
        if let transfer { days.insert(transfer.day) }
        for day in days.sorted() where day <= today {
            if let transfer, transfer.day == day {
                earned += transfer.adjustment
                importedGrade = StudyTier(units: earned).grade
            }
            let next = StudyTier(units: earned).index + 1
            earned += StudyTier.credit(on: day, studyMS: history.days[day]?.studyMS ?? 0)
            if next < StudyTier.thresholds.count, earned >= StudyTier.thresholds[next] * StudyTier.perPoint {
                promotions.append(TierPromotion(index: next, day: day))
            }
        }
        tier = StudyTier(units: earned)
    }
}

/// On initial load, seed the high-water mark silently. Reopening the window,
/// reclassifying a minute twice, or recovering from a read error cannot re-celebrate a tier.
struct PromotionTracker {
    private var highest: Int?

    mutating func observe(_ ledger: TierLedger) -> TierPromotion? {
        guard ledger.complete else { return nil }
        let previous = highest
        highest = max(previous ?? 0, ledger.tier.index)
        guard let previous, ledger.tier.index > previous else { return nil }
        return ledger.promotions.last
    }
}
