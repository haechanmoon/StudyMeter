import Foundation

/// Only consecutive failed checks create a warning. There is no polling, disk
/// state or captured content here; the existing measurements supply the checks.
struct MeasurementHealth: Equatable {
    enum Check: CaseIterable {
        // Keep the most consequential issue visible when several overlap.
        case storage, titles, screen, chrome, camera
    }

    private var pending: [Check: Date] = [:]
    private var active: Set<Check> = []

    var issue: Check? { Check.allCases.first { active.contains($0) } }

    mutating func observe(_ check: Check, failed: Bool, at now: Date) {
        guard failed else {
            pending[check] = nil
            active.remove(check)
            return
        }
        guard !active.contains(check) else { return }
        switch check {
        case .storage, .titles:
            break  // Never delay reporting a write failure.
        case .screen, .chrome, .camera:
            guard let first = pending[check], now >= first else {
                pending[check] = now
                return
            }
            if check == .screen && now.timeIntervalSince(first) < 10 { return }
            pending[check] = nil
        }
        active.insert(check)
    }

    var cameraWarning: Bool { active.contains(.camera) }

    mutating func recordCamera(_ result: CameraCheck, at now: Date) {
        guard result.outcome != .cancelled else { return }
        // Both attempts failed. Show the warning now instead of waiting
        // through another minute of inactivity. A recovered retry is healthy.
        if result.retried && !result.successful { observe(.camera, failed: true, at: now) }
        observe(.camera, failed: !result.successful, at: now)
    }

    mutating func reset() { self = Self() }
}
