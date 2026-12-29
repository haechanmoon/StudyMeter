import Foundation

/// All elapsed time is kept below the presentation layer. Wall time determines
/// the Seoul day. A discontinuity or an unsampled sleep gap is never backfilled.
struct MeterInstant {
    let ms: Int
    let uptimeMS: Int
    init(ms: Int = Int(Date().timeIntervalSince1970 * 1000),
         uptimeMS: Int = Int(ProcessInfo.processInfo.systemUptime * 1000)) {
        self.ms = ms
        self.uptimeMS = uptimeMS
    }
    var date: Date { Date(timeIntervalSince1970: Double(ms) / 1000) }
    func follows(_ start: MeterInstant) -> Bool {
        let diff = ms - start.ms, active = uptimeMS - start.uptimeMS
        return diff >= 0 && diff <= 15_000 && active >= 0 && abs(active - diff) <= 250
    }
}

/// The private title travels only to ChatTitleStore, never through Codable.
struct Reading: Equatable {
    var row: MinuteRecord
    var chat: String?
    init(_ category: Category, _ reason: String, app: String = "", domain: String = "",
         bundle: String? = nil, chat: String? = nil) {
        row = MinuteRecord(time:"", category:category, app:app, title:domain, reason:reason, bundleID:bundle)
        self.chat = row.isChatStudy ? chat.flatMap(ChatTitle.clean) : nil
    }
}
struct TimedPiece {
    let day: String
    var row: MinuteRecord
    let chat: String?
}

struct MeterClock {
    private(set) var current: Reading?
    private var mark: MeterInstant?
    private(set) var pending = [TimedPiece]()
    private(set) var studyMS = 0
    mutating func resolveChrome(_ value: Reading, at now: MeterInstant) {
        guard current == nil, let mark, now.follows(mark), now.ms - mark.ms <= 1_800,
              !value.row.title.isEmpty, Classifier.isChrome(value.row.app) else { return }
        current = value
    }
    @discardableResult
    mutating func transition(to next: Reading?, at end: MeterInstant) -> Bool {
        defer { current = next; mark = end }
        guard let start = mark, let current else { return true }
        guard end.follows(start) else { return false }
        var cursor = start.ms
        while cursor < end.ms {
            let offset = cursor % 60_000
            let count = min(end.ms - cursor, 60_000 - offset)
            let wall = Date(timeIntervalSince1970: Double(cursor / 1000))
            let key = StudyDay.key(wall)
            var row = current.row
            row.time = MinuteRecord.timeText((cursor / 60_000 + 9 * 60) % 1440)
            row.durationMS = count
            row.offsetMS = offset
            if let last = pending.last, last.day == key, last.chat == current.chat, last.row.adjoins(row) {
                pending[pending.count-1].row.durationMS = last.row.elapsed + count
            } else {
                pending.append(TimedPiece(day:key, row:row, chat:current.chat))
            }
            if row.category == .study { studyMS += count }
            cursor += count
        }
        return true
    }
    mutating func committed(through days: Set<String>) {
        pending.removeAll { days.contains($0.day) }
        studyMS = pending.reduce(0) { $0 + ($1.row.category == .study ? $1.row.elapsed : 0) }
    }
}

extension MinuteRecord {
    func adjoins(_ other: MinuteRecord) -> Bool {
        durationMS != nil && time == other.time && endMS == other.startMS &&
        category == other.category && app == other.app && bundleID == other.bundleID &&
        title == other.title && reason == other.reason
    }
}

extension Store {
    /// Retry-safe: an old whole-minute sample or a previously committed slice
    /// already covers its own interval, including on an in-minute relaunch.
    func commit(_ parts: [TimedPiece], day: String, titles: ChatTitleStore?) throws -> Bool {
        var rows = try load(day:day)
        var endOffsets = [String:Int]()
        for r in MinuteRecord.validated(rows) {
            endOffsets[r.time] = (r.offsetMS ?? 0) + r.elapsed
        }
        var lookup = [String:String]()
        var changed = false
        var titlesOK = true
        if let titles, parts.contains(where: { $0.row.isChatStudy }) {
            do { lookup = try titles.load(day:day) }
            catch { titlesOK = false }
        }
        var newTitles = [String:String]()
        for part in parts where part.day == day {
            var row = part.row
            guard let offset = row.offsetMS, let length = row.durationMS,
                  (0..<60_000).contains(offset), (1...(60_000-offset)).contains(length),
                  MinuteRecord.clockMinutes[row.time] != nil else { continue }
            let start = max(offset, endOffsets[row.time] ?? 0)
            guard start < offset + length else { continue }
            row.offsetMS = start
            row.durationMS = offset + length - start
            endOffsets[row.time] = offset + length
            changed = true
            if let last = rows.last, last.adjoins(row),
               !row.isChatStudy || (titlesOK && (newTitles[last.titleKey] ?? lookup[last.titleKey]) == part.chat) {
                rows[rows.count - 1].durationMS = last.elapsed + row.elapsed
            } else {
                rows.append(row)
                if let title = part.chat, row.isChatStudy { newTitles[row.titleKey] = title }
            }
        }
        if changed { try save(rows,day:day) }
        if titlesOK, let titles, !newTitles.isEmpty {
            do { try titles.saveEntries(newTitles,day:day) }
            catch { titlesOK = false }
        }
        return titlesOK
    }
}
