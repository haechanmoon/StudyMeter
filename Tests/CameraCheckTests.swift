import Foundation

private enum CameraStep: Sendable {
    case beforeStart, firstAttempt, reconnect, secondAttempt
}

/// No hardware, permissions, or wall-clock delays. A child task can cancel
/// itself at an exact boundary without cancelling the rest of the test suite.
private func simulatedCamera(_ first: CameraOutcome, then second: CameraOutcome = .person,
                             cancelAt: CameraStep? = nil) async -> (CameraCheck, [CameraStep]) {
    await Task.detached {
        var steps: [CameraStep] = []
        func step(_ value: CameraStep) {
            steps.append(value)
            if cancelAt == value { withUnsafeCurrentTask { $0?.cancel() } }
        }
        if cancelAt == .beforeStart { step(.beforeStart) }
        let result = await CameraCheck.run(attempt: { retry in
            step(retry ? .secondAttempt : .firstAttempt)
            return retry ? second : first
        }, beforeRetry: { step(.reconnect) })
        return (result, steps)
    }.value
}

func runCameraCheckTests() async {
    let retrySteps: [CameraStep] = [.firstAttempt, .reconnect, .secondAttempt]
    for outcome in [CameraOutcome.person, .empty, .permission, .missing, .cancelled] {
        let (result, steps) = await simulatedCamera(outcome)
        check("No reconnect for \(outcome)", steps == [.firstAttempt] &&
              result == CameraCheck(outcome: outcome, retried: false))
        let expected: Presence = outcome == .person ? .present : outcome == .empty ? .absent : .unknown
        check("Camera presence for \(outcome)", result.outcome.presence == expected &&
              result.successful == (expected != .unknown))
    }

    for failure in [CameraOutcome.noVideo, .stalled, .startup, .analysis] {
        let (restored, steps) = await simulatedCamera(failure, then: .person)
        check("Camera recovers once from \(failure)", steps == retrySteps && restored.retried &&
              restored.successful && restored.outcome.presence == .present)
        let (failed, attempts) = await simulatedCamera(failure, then: failure)
        check("Broken feed never reports an empty chair for \(failure)", attempts == retrySteps &&
              failed.retried && !failed.successful && failed.outcome == failure &&
              failed.outcome.presence == .unknown)
    }

    let (unplugged, _) = await simulatedCamera(.noVideo, then: .missing)
    check("Camera unplugged during reconnect reports the latest reason", unplugged.outcome == .missing)
    let (empty, _) = await simulatedCamera(.noVideo, then: .empty)
    check("An empty chair still confirms a working stream", empty.successful &&
          empty.outcome.presence == .absent && empty.retried && empty.message != unplugged.message)

    for boundary in [CameraStep.beforeStart] + retrySteps {
        let (result, steps) = await simulatedCamera(.noVideo, then: .person, cancelAt: boundary)
        check("Cancellation at \(boundary) stops the check and ignores late success",
              result.outcome == .cancelled && steps.last == boundary && !result.successful)
    }

    var health = MeasurementHealth()
    let t = Date(timeIntervalSince1970: 1_800_000_000)
    let (failed, _) = await simulatedCamera(.noVideo, then: .stalled)
    health.recordCamera(failed, at: t)
    check("Two failed attempts surface a warning", health.issue == .camera)
    health.recordCamera(CameraCheck(outcome: .cancelled, retried: false), at: t)
    check("Cancelling a check does not erase a real failure", health.cameraWarning)
    health.observe(.screen, failed: true, at: t)
    health.observe(.screen, failed: true, at: t.addingTimeInterval(15))
    check("Camera warning stays visible alongside screen permission", health.issue == .screen && health.cameraWarning)
    health.recordCamera(empty, at: t.addingTimeInterval(60))
    check("Healthy stream clears only camera warning even without person", !health.cameraWarning && health.issue == .screen)
    health.reset()
    let blocked = CameraCheck(outcome: .permission, retried: false)
    health.recordCamera(blocked, at: t)
    check("Single camera permission failure is transient", health.issue == nil)
    health.recordCamera(blocked, at: t.addingTimeInterval(60))
    check("Repeated camera permission failure is visible", health.issue == .camera)
}
