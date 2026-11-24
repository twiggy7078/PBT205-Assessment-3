# Assessment 3 status

Updated 24 November 2026 by Angelo. Current inspection is based on `angelo/testing-and-query` at `996f410`, plus the local testing work prepared for commit.

| Area | Current evidence | Remaining work |
|---|---|---|
| FR-07 board-size warning | Implemented; PR #4 conflicts resolved in `996f410`; seven unit tests | Teammate review, merge and repeat live mismatch check |
| TR-03 automated testing | 18 tracker regression tests adapted to the current API; Sprint 1 warnings-as-errors build succeeded; 96/96 solution tests passed | Commit tests and CI; verify the GitHub Actions run after pushing |
| FR-01 to FR-03 presence | Person/tracker implementation and eleven presence tests are present | Live validation; GUI removal handler missing; strict expiry timing must be measured |
| Query | Source review confirms correlation filtering and a 15-second timeout; October live results retained below | Repeat A3 concurrency, duplicate-name, empty-history and timeout checks |
| FR-04 flag command | No Flag.Cli project in this checkout | Jane to deliver; manual infection publishing is interim only |
| FR-08 / TR-06 | No JSON history persistence or durable/manual-ack tracker consumer found | Jacobo to implement or group to record an agreed scope change |
| Acceptance and performance | Current integrated TC-01 to TC-08 and ten-person performance checks not yet recorded | Angelo coordinates execution and captures actual results |
| Report and demo | Angelo owns quality results, risks/constraints, reflection input, individual reflection and feature/code demo | Write from evidence; group review and recording still needed |

Details, commands, readiness and open issues: `docs/a3-integration-tests.md`.

## Historical Assessment 1 status

The material below is retained as an October record. Its implementation status, ownership and platform statements do not describe the current Assessment 3 work; use the current section above and the A3 task split.

# Where we are

Last updated: 7 October 2026. Update this file when you finish something.

## Who is doing what

| Person | Working on |
|---|---|
| Andrew | Middleware, shared library, Tasks 1 and 2 code. Integration support for Task 3 |
| Jane | Reports for Tasks 1 and 2 (writing packs are in the Assessment 1 folder) |
| Jacobo | Task 3: the `person` and `tracker` applications |
| Angelo | Task 3: the `query` application, checking the whole thing builds and runs on Windows and organising the group test session |

## Quick view

| Part | State | Who |
|---|---|---|
| RabbitMQ on the NAS, accounts, Tailscale access | Done | Andrew |
| Shared library (`Pbt205.Messaging`) | Done, reused by every task | Andrew |
| **Task 1** chat command-line app | Done and tested | Andrew |
| **Task 1** chat window (final product) | Built, needs a real run by someone | Andrew |
| **Task 2** order book and matching | Done, 21 checks passing | Andrew |
| **Task 2** `sendOrder` and `exchange` | Done and tested live | Andrew |
| **Task 2** trading window (final product) | Done | Andrew |
| **Task 3** `person` and `tracker` | Written and merged into main. Not yet run against the broker by the group | Jacobo |
| **Task 3** `query` | Implemented and pushed to main. tested acriss two coputers including newest-first results, empty histories and the 15 second timeout  | Angelo |
| **Task 3** tracing window | Done. Tested with four people and the tracker on 3 October | Andrew |
| Report 3 (contact tracing) | Waiting on the apps being finished and tested | |
| Report 1 (chat) | Being written | Jane |
| Report 2 (trading) | Being written | Jane |
| Group test with everyone connected | Not done | Everyone |
| Three demo videos, one per task | Not started. See `docs/demo-videos.md` | |

## Task 3 Query testing - 7 October 2026

Angelo implemented the query command line application

Verified: 
* Help and argument validation
* Connection to the shared RabbitMQ broker through Tailscale
* Empty Contact History
* Contact lookups for both participants, displayed newest first
* successful operation across two computers with a teammate
* a 15 second timeout when the tracker is stoppe
* the application exits after displaying the response or timeout
* the solution builds successfully on Windows


## What needs doing, roughly in order

### 1. Task 3: contact tracing (the big one)

Three command-line apps plus a window. The message contracts are already agreed in
`docs/message-contracts.md`, and `Pbt205.Tracing` has the classes stubbed out with notes.

* `person <endpoint> <person-id> [--moves-per-second n] [--board-size n]` starts at a random square
  and publishes a new position every so often. It must not walk off the board.
* `tracker <endpoint>` keeps everyone's current position, records a contact whenever two people are
  on the same square, and answers queries.
* `query <endpoint> <person-id>` asks who someone has been in contact with, prints the answer newest
  first, and exits. It uses a correlation id so it only reads its own answer.
* A window showing the board and letting you look up a person.

Follow `src/Chat.Cli/Program.cs` for the argument handling and `src/Exchange.Cli/Program.cs` for the
pattern of a long-running app that keeps state.

### 2. A group test with all four of us

We have only ever run these on one or two machines. We need one session with everyone connected at
once, for the reports and for the teamwork evidence:

* Everyone in the same chat room, sending messages.
* One person runs `exchange`, the others send orders under their own names.
* Screenshots: the chat window, the trading window with a trade, the exchange console, and the
  RabbitMQ management page (Overview with traffic, and Connections showing all four of us).

### 3. Finish the reports

Reports 1 and 2 are drafted (in the Assessment 1 folder, not in this repo). Each still needs:

* Group member names and who did what, with commits as evidence.
* The screenshots from the group test.
* The repository URL and the submission date.
* A read-through by everyone, since we all put our names to them.

### 4. Before submitting

* Check the whole thing runs against a local RabbitMQ in Docker, since the marker cannot reach the
  NAS. `dotnet run --project src\Chat.Cli -- Marker1 5672` with the guest login.
* `dotnet build` with no warnings.
* Ask the facilitator whether they want a demonstration or a recording as well as the code.

## How to pick something up

1. `git pull`
2. Put your name against it in the table above, commit that change, and push it, so nobody doubles up.
3. Read `docs/message-contracts.md` before writing anything that sends a message.
4. Small, frequent commits. The history is our teamwork evidence.

## Task 3 is split between two people

Jacobo has `person` and `tracker`, which are tested against each other. Angelo has `query` and the
contact tracing window, both of which only read messages, so they can be built from the contracts in
`docs/message-contracts.md` before the other half is finished.

**Agree these together before either of you starts**, because they sit on the boundary between the
two halves. They are set out with suggested answers in section 3 of the Task 3 build pack:

* When exactly a contact is recorded, and whether it is recorded for both people.
* How the query application gets only its own answer (the `correlationId` in the contract).
* What happens when someone tries to move off the board.
* How movement speed is expressed as a start-up argument.

Write the decisions into `docs/message-contracts.md` so report 3 can quote them later.

## Still unowned

* The group test session with all four of us connected, and the screenshots the three reports need.
  Angelo is organising this.
* Submission checks: clean build, the whole thing run against a local RabbitMQ in Docker the way the
  marker will run it, and the three reports agreeing with each other.
* Somebody other than Andrew building and running both windows, since they have only ever run on one
  machine.

## Platforms

The command-line applications target plain .NET and run on Windows, macOS and Linux. Both windows
use Windows Forms, so they build anywhere but only run on Windows. Angelo is on a Mac, so the
contact tracing window needs a Windows owner, and Angelo instead checks that the solution builds and
the console apps run on macOS, which is what the facilitator will see.

Our facilitator uses a Mac, so he will not be able to run the windows himself. The three demo videos
are how the final products get assessed. Say so in one line in each report.

## Open points from the Task 3 review (pull request #1)

Merged on 3 October. None of these blocked the merge, but they need settling:

* ~~Renaming undocumented~~, ~~clamping line wrong~~, ~~board size undecided~~: all three are now
  written up in `docs/message-contracts.md` (3 October). The group chose option A on board size:
  everyone passes the same `--board-size` for a run and the window is set to match, rather than
  carrying the size in the messages. Report 3 should cover it as a limitation.
* **Leftovers in `ContactTracker`:** `_nameCounters` and `_lastSeen` are written but never read.
  `_lastSeen` would be the basis for dropping people who stop running, which is the ghost-on-the-
  board problem, if anyone wants to finish that thought.
