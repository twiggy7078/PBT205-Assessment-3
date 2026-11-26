# Assessment 3 integration test record

Owner: Angelo. This is the execution record for the A2 test plan, not evidence that a test has passed.

## Session details

Record the date, commit SHA (`git rev-parse HEAD`), participants and machines, .NET version, broker (local Docker or shared), board size and movement rate for each session. Use separate records for 22 and 27 November, or record the actual date if either session moves. Keep screenshots and logs with the session record. Never include passwords.

Run only one tracker for a test session. Use the same board size in all person apps and the window for normal acceptance tests; use mismatched sizes only for TC-07. FR-07 warns but does not reconcile board sizes. Start the window before creating contacts or sending infection flags because it does not replay past events.

## Automated verification on 24 November 2026

- Base commit: `996f410b65432ac3b81fd14fdccef72d6422c35d`, with Angelo's previously untracked regression tests and the Sprint 2 documentation/workflow changes. This is not a clean-checkout result.
- Angelo confirmed `dotnet build PBT205.Prototypes.sln --configuration Release -warnaserror` succeeded in Sprint 1.
- Sprint 1 test output: **96 total, 96 passed, 0 failed, 0 skipped**, across tracing, chat and trading. Runtime reported by xUnit: .NET 10.0.12. SDK inspected for Sprint 2: 10.0.401.
- The tracing regression file contains 18 tests. Three older tests were adapted to the current public tracker API after `ClientIdFor` became private; an `Asssert` typo was corrected. Seven board-size tests and eleven presence tests are also present.
- Original machine-local evidence: the three `TestResults/avelo_ANGELO_2026-11-24_17_36_31_net10.0*.trx` files. `TestResults/` is ignored by Git; retain the files for the report.
- Sprint 2 verification: the warnings-as-errors Release build passed with zero warnings and zero errors using `--no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false`. A further test run from the agent session stalled before reporting results and was stopped; the verified 96/96 result above remains Angelo's completed Sprint 1 run, not a new Sprint 2 run.
- These broker-free results do not prove GUI removal, concurrent broker queries, real alert latency, or persistence. TC-01 through TC-08 below remain unexecuted for the integrated branch.

## Query review on 24 November 2026

Source inspection confirms that Query.Cli subscribes before publishing, generates a unique correlation ID, filters responses by that ID, waits 15 seconds for an answer, and returns exit code 3 on timeout. Broker failures return exit code 2. The tracker echoes the correlation ID and queries the case-insensitive history store. No query code changes were needed for this review.

The October query tests in `docs/status.md` are historical evidence. Repeat concurrent queries (including the same person), empty histories, duplicate names and timeout against the current integrated branch before claiming A3 integration passes.

## Requirement tests

Readiness was refreshed on 24 November 2026 from source inspection at base commit `996f410`, with the local regression tests included. Replace it with dated actual results after execution; do not mark blocked work as passed.

| Test | Requirement and expected result | Initial readiness | Actual result and evidence |
|---|---|---|---|
| TC-01 | FR-01: stop a person with Ctrl+C; tracker and window remove them within 1 second | Tracker/person implementation and unit coverage present; GUI removal blocked by INT-02 | Not run |
| TC-02 | FR-02: kill a person process; removal occurs within 6 seconds of the last received heartbeat | Heartbeat/expiry implementation and unit coverage present; live timing pending (INT-03), GUI removal blocked by INT-02 | Not run |
| TC-03 | FR-02: person moves at 0.2 moves/second but sends heartbeats; person remains active for multiple expiry periods | Heartbeat implementation and slow-mover unit test present; live execution pending | Not run |
| TC-04 | FR-03: move onto a removed person's previous square; neither history receives a new contact with the removed person | Removal implementation and unit coverage present; live execution pending | Not run |
| TC-05 | FR-04/05: establish A-B and A-C contacts; flag A; B and C receive one alert each, A and unrelated D receive none | Alert code exists; final command test blocked until Flag.Cli is delivered. Manual infection publishing is an interim check only | Not run |
| TC-06 | FR-06: repeat TC-05 with window open; A is infected/red, B and C exposed/orange; console and GUI agree | Ready for interim manual flag test; record the trigger used | Not run |
| TC-07 | FR-07: start people with board sizes 10 and 20; tracker warns once per mismatched client and names both sizes | FR-07 implemented on this branch with seven unit tests; repeat the live mismatch check after integration | Not run |
| TC-08 | FR-08: record contacts, stop/restart tracker, query same resolved names; contacts are preserved | Blocked: no history persistence | Not run |

For repeatable contacts, use a small board, watch tracker contact logs and query to confirm A-B/A-C exist before flagging. Ensure D has not met A. Retain the before/after query output. Repeated contacts must still produce only one alert per distinct contact for that flag.

## Additional integration checks

- Run two queries concurrently, including two queries for the same person; each must accept only its own correlated reply and exit.
- Stop the tracker, run a query and record the 15-second timeout and exit code 3. Distinguish this from broker connection failure (exit code 2).
- Query an unknown person and a known person with no contacts. Both currently return empty histories; the protocol does not distinguish them.
- Start two people with the same name. Check resolved names, separate histories, alert routing, GUI lookup and infected/exposed highlighting. The GUI currently displays raw names, so it may disagree with tracker-resolved names.
- Execute the final scenario against both local Docker and the shared broker. Record which was used for every result.
- TR-06: once durable queues/manual acknowledgements and persistence are implemented, exercise interrupted processing and restart recovery. Durable exchanges alone do not meet this requirement.

## Performance check TR-05

Use ten person processes with distinct names, each at one move per second. Record board size, hardware, broker location and network conditions. Confirm the intended contacts exist before flagging.

Measure elapsed time from publishing a flag to each intended console receiving its alert. Do not use `ExposureAlert.AlertedAt` alone: that timestamp is assigned by the tracker, not by the receiving console. Prefer a same-machine instrumented measurement with a monotonic clock; synchronise clocks if comparing timestamps across machines. Record the maximum observed latency and the number of trials; the limit is 2 seconds.

For expiry, measure from the last heartbeat received by the tracker to removal, then check the GUI also removes the marker. Record polling interval and any scheduling delay; the requirement is removal within 6 seconds. Do not start timing only when a later screenshot is captured.

## Defect and retest log

For each failure record: test ID, reproduction steps, expected/actual behaviour, evidence filename, owner, fixing commit, retest date and retest result. Retain the original failure as evidence of what testing changed.

| ID | Finding and evidence | Owner / next action | Status |
|---|---|---|---|
| INT-01 | The regression tests referenced the removed public `ClientIdFor` API; the first integrated build failed with five CS1061 errors. | Angelo: adapt tests to public board/presence/removal behaviour. Sprint 1 retest: warnings-as-errors build succeeded and 96/96 tests passed. | Resolved locally; included in this testing commit |
| INT-02 | `Tracing.Gui/MainForm.cs` has no presence subscription or removal handler. Tracker removal alone cannot remove GUI markers. Found by source inspection, not a live test. | Jacobo and Andrew: coordinate GUI handling of `PresenceKind.Removed`; Angelo retests TC-01/02 and duplicate-name display. | Open; GUI portion of acceptance blocked |
| INT-03 | Tracker checks expiry every one second, using a six-second age threshold. Detection may occur after six seconds depending on timer phase and scheduling. | Jacobo / Angelo: measure from last tracker-received heartbeat; agree and implement a correction if the strict six-second target is exceeded. | Open timing risk; not a measured failure |
| INT-04 | No Flag.Cli project is present in this checkout. | Jane: deliver the command; Angelo executes TC-05 using the final command. | Open; final flag flow blocked |
| INT-05 | History is memory-only and MessageBus subscriptions use automatic acknowledgements. JSON persistence/durable tracker consumption are not implemented in the inspected checkout. | Jacobo: deliver FR-08/TR-06 or document an agreed scope change. | Open; TC-08/recovery blocked |

## Acceptance

Every Must requirement must pass, the final Flag.Cli flow must be demonstrated without the manual management-page workaround, and no known defect may block the demonstration. Report Should items delivered or dropped explicitly. Report unexecuted tests and environmental limitations honestly.
