import Foundation

func runMeasurementHealthTests() {
    var health = MeasurementHealth()
    let t = Date(timeIntervalSince1970: 1_800_000_000)
    func probe(_ kind: MeasurementHealth.Check, _ seconds: Double, failed: Bool = true) {
        health.observe(kind, failed: failed, at: t.addingTimeInterval(seconds))
    }

    check("No permanent health notice", health.issue == nil)
    probe(.screen, 0)
    probe(.screen, 2)
    probe(.screen, 9)
    check("No screen notice while first checks settle", health.issue == nil)
    probe(.screen, 10)
    check("Persistent loss of screen permission", health.issue == .screen)
    probe(.screen, 11, failed: false)
    check("Permission recovery clears warning", health.issue == nil)

    for kind in [MeasurementHealth.Check.chrome, .camera] {
        probe(kind, 0)
        probe(kind, 5, failed: false)
        probe(kind, 10)
        check("One \(kind) failure after recovery is transient", health.issue == nil)
        probe(kind, 15)
        check("Consecutive \(kind) failures are visible", health.issue == kind)
        probe(kind, 16, failed: false)
        check("Successful \(kind) check clears warning", health.issue == nil)
    }

    probe(.screen, 0)
    probe(.screen, 13)
    probe(.titles, 15)
    check("Private title write failure takes priority immediately", health.issue == .titles)
    probe(.storage, 16)
    check("Record write failure outranks overlapping issues", health.issue == .storage)
    probe(.storage, 17, failed: false)
    check("Clearing one failure preserves another", health.issue == .titles)
    probe(.titles, 18, failed: false)
    check("Persistent permissions issue remains until resolved", health.issue == .screen)
    probe(.camera, 19)
    health.reset()
    probe(.camera, 20)
    check("Reset forgets both active and pending failures", health.issue == nil)
}
