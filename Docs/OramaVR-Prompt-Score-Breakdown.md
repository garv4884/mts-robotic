# Prompt for the OramaVR Medical chat: STEVE's error metrics and score breakdown in the report

Paste everything below the line into the OramaVR Medical chat (working folder `D:\Unity projects\OramaVRMedical`).
It builds on the earlier "open the report directly" prompt; do that one first if it is not done yet.

---

STEVE (the Level 3 robotic-surgery app, `D:\Unity projects\STEVE-main`) now detects every trainee error and sends
a line-by-line score breakdown with its result. The protocol is still v1: the new keys are extra, so an older
reader ignores them, but OramaVR should show them in the report.

## What STEVE sends now (verified 2026-11-21)

Example from a real run (Editor file transport, `%TEMP%/OramaVR-SteveLink/result.uri`):

```
oramavrmedical://steve-result?v=1&session=test-step4&task=Training1_LR&status=aborted&time=26.4&targets=0&targetsTotal=1&pathL=0.001&pathR=0.020&clutch=0&grasps=0&drops=0&contacts=1&score=0.0&sim=0&oov=0.0&pauses=0&view=surgeon&input=controllers&scale=1%3A2&finished=2026-11-21T11%3A49%3A59Z&clashes=0&tissue=0&missed=0&contactTime=22.2&push=11.6&hard=1&breakdown=Targets%200%20%2F%201%3A0.0%3BCollisions%20x1%3A-3.0%3BForceful%20contact%20x1%3A-2.0
```

New keys (in `SteveResult`):

| Key | Field | Meaning |
|---|---|---|
| `clashes` | `toolClashes` | the two instruments collided with each other |
| `tissue` | `tissueDamage` | an instrument went more than 5 mm into an organ (procedures) |
| `missed` | `missedGrasps` | jaws closed at an object or target that was not grasped |
| `contactTime` | `contactSeconds` | seconds the instrument or a held object touched equipment |
| `push` | `maxPushMm` | hardest push past a surface the tool was stopped at, in mm (how hard the trainee pressed) |
| `hard` | `hardContacts` | times the instrument or a held object was forced more than 8 mm past a surface |
| `breakdown` | `breakdown` | the score line by line: `label:points;label:points` (the first line is completion, then each penalty; points are negative for penalties) |

Meanings that changed: `contacts` is now instrument collisions with equipment or obstacles (it was obstacle
touches only); `drops` is now an object released and not re-grasped within 1.5 s, and not left on a target.

The score is: completion (100 if completed, else up to 60 for the share of targets reached), minus time over par
(up to 20), collisions (3 each, up to 20), forceful contact (2 each, up to 10), instrument clashes (3 each, up to
12), tissue damage (5 each, up to 25), drops (5 each, up to 15), missed grasps (2 each, up to 10), time out of view
(1 per 2 s, up to 10) and extra travel over the task's budget (up to 10), clamped to 0-100. The breakdown lists
exactly the lines that applied, so the report can show where the points went without recomputing anything.

## What to do

1. **Protocol file.** Copy `D:\Unity projects\STEVE-main\Assets\SteveLink\Runtime\SteveLinkProtocol.cs` over
   `Assets/SteveLink/Runtime/SteveLinkProtocol.cs` **verbatim** (the two copies must stay identical). It adds the
   fields above and `SteveResult.BreakdownLines()`, which parses `breakdown` into (label, points) pairs. Check that
   it compiles and that nothing else depended on the old field list.
2. **Report content.** In `SteveReportPanel` (the STEVE "Robotic console" results in the report):
   * Add an **Errors** group: collisions, forceful contact, instrument clashes, tissue damage, drops, missed
     grasps, plus contact time and the hardest push (mm). Show a zero as a clean result (for example a tick), not
     as a blank.
   * Add a **Score breakdown** list from `BreakdownLines()`: each label with its points, the completion line in
     green, penalties in red, and the total `score` underneath. If `breakdown` is empty (a result from an older
     STEVE build, or a simulated one), hide the list and show the totals as now.
   * Keep the existing fields (time, targets, path, clutches, grasps, out of view, pauses, view, input, scale,
     finish time) and the simulated marker. Make sure the panel still fits the report layout in VR (scroll or two
     columns if needed).
3. **MAGES score.** Keep using the STEVE `score` as the step's score (`ReportScoreFix.ScoreOverride`); do not
   recompute it from the fields.
4. **Test.** Editor: with a pending session, drop a `result.uri` like the example (with that session id) into
   `%TEMP%/OramaVR-SteveLink/` and check the report shows every new value and the three breakdown lines; then
   drop one without the new keys and check the report still works. Report what you verified, with a screenshot of
   the report.

Do not change: the schemes (`stevesim`, `oramavrmedical`), the existing query keys, the session matching, the
package ids (`com.oramavr.medical`, `com.oramavr.steve`), or anything on the STEVE side.
