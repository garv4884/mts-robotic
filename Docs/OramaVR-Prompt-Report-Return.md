# Prompt for the OramaVR Medical chat: open the report directly when STEVE returns

Paste everything below the line into the OramaVR Medical chat (working folder `D:\Unity projects\OramaVRMedical`).

---

STEVE (the Level 3 robotic-surgery app, `D:\Unity projects\STEVE-main`) returns to OramaVR Medical with a deep link
when a task ends. Today OramaVR then reopens the Robotic Surgery scene and presses the procedure's Start for the
trainee (`SteveLink.Resume` / `AutoStartForReport`), so the trainee sees the start of the procedure again before
the report, and it fails if Start or an earlier step needs the trainee. I want the trainee to land **directly on
the report** (the MAGES Session Overview with the STEVE "Robotic console" results), every time, whether OramaVR was
still running in the background or was killed by Quest while STEVE ran.

## What STEVE sends (verified 2026-11-20)

STEVE opens an Android `VIEW` intent (`FLAG_ACTIVITY_NEW_TASK`) with this URI; in the Editor it writes the same
URI to `%TEMP%/OramaVR-SteveLink/result.uri`. Example from a real run:

```
oramavrmedical://steve-result?v=1&session=claude-test-1&task=Training1_LR&status=aborted&time=8.6&targets=0&targetsTotal=1&pathL=0.001&pathR=0.044&clutch=0&grasps=0&drops=0&contacts=0&score=0.0&sim=0&oov=7.0&pauses=1&view=surgeon&input=controllers&scale=1%3A2&finished=2026-11-20T17%3A12%3A20Z
```

* `session` is the id OramaVR created when it launched STEVE (kept in PlayerPrefs as the pending session).
* `status` is `completed`, `timeout` or `aborted`; `score` 0-100.
* New keys (still protocol v1, older readers ignore them): `oov` = seconds an instrument worked outside the
  endoscope view, `pauses`, `view` (surgeon / console / overview), `input` (controllers / hands / gloves), `scale`
  (motion scale, e.g. 1:2), `finished` (UTC time STEVE ended the task).

## What to do

1. **Protocol file.** Copy `D:\Unity projects\STEVE-main\Assets\SteveLink\Runtime\SteveLinkProtocol.cs` over
   `Assets/SteveLink/Runtime/SteveLinkProtocol.cs` **verbatim** (the two copies must stay identical; STEVE's copy
   gained the fields above in `SteveResult`). Check that it compiles and that nothing else depended on the old
   field list.
2. **Report straight away.** When a result for the pending session arrives (`Application.absoluteURL` on a cold
   start, `Application.deepLinkActivated` on a warm start, or the desktop `result.uri`):
   * Do not run the procedure again and do not press Start for the trainee. Go straight to the report: the MAGES
     Session Overview / report screen for the Robotic Surgery procedure, with the STEVE score applied
     (`ReportScoreFix.ScoreOverride`) and the `SteveReportPanel` metrics shown. Find how MAGES shows its report at
     the end of a procedure and reach that state directly (e.g. complete or skip the remaining actions, or open
     the report UI with the stored data); explain which MAGES API you used and why.
   * Warm start (OramaVR still in the "Robotic console" step): complete that step and skip anything left, so the
     report opens at once.
   * Cold start (OramaVR was killed): load what the report needs from PlayerPrefs (pending session, the task, the
     stored result URI, and anything else MAGES needs for its overview, such as which procedure / level it was);
     store any of that at launch time if it is not stored yet.
   * Ignore results for another or an old session (as now), and keep a simulated result marked "simulated".
3. **Report content.** In `SteveReportPanel`, show the new fields too: time out of view, pauses, view, input and
   motion scale, and the finish time, next to the existing ones.
4. **Cleanup.** Clear the pending session and the stored result once the report has shown them
   (`SteveLink.Consume`), so a later app start does not open an old report.
5. **Test.** Editor: with a pending session, drop a `result.uri` (like the example, with that session id) into
   `%TEMP%/OramaVR-SteveLink/`, both while the Robotic scene waits and from the main menu (cold-start path).
   Quest: `adb shell am start -a android.intent.action.VIEW -d "<the URI>"` while OramaVR runs, and again after
   `adb shell am force-stop com.oramavr.medical`; both must open the report directly. Report what you verified.

Do not change: the schemes (`stevesim`, `oramavrmedical`), the query keys, the session matching, the package ids
(`com.oramavr.medical`, `com.oramavr.steve`), or anything on the STEVE side.
