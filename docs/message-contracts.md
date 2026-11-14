# Message contracts

Every app agrees on these before anyone writes code, because mismatched messages are where
group projects lose time during integration. Change them only by agreement, and tell the team.

**Version 2, 14 November 2026.** Version 2 adds what the Assessment 3 extension needs: the
`presence`, `infection` and `alert` topics and a board size in position messages (TR-02 in the A2
report). Nothing in version 1 was removed or renamed, so the chat and trading apps are unaffected.
See [Changes in version 2](#changes-in-version-2) at the end.

All messages are UTF-8 JSON with camelCase names and enums written as text.
Topic names live in `src/Pbt205.Messaging/Topics.cs`. Every topic is a RabbitMQ topic exchange.

| Topic (exchange) | Routing key | Published by | Read by | Message |
|---|---|---|---|---|
| `room` | room name (`general`) | chat | chat | `ChatMessage` |
| `orders` | stock symbol (`XYZ`) | sendOrder | exchange | `OrderMessage` |
| `trades` | stock symbol | exchange | GUI, anyone watching | `TradeMessage` |
| `book` * | stock symbol | exchange | trading GUI | `BookSnapshot` |
| `position` | person id | person | tracker, GUI | `PositionMessage` (v2 adds `boardSize`) |
| `query` | person id | query | tracker | `ContactQuery` |
| `query-response` | person id | tracker | query, GUI | `ContactQueryResponse` |
| `presence` (v2) | person id | person, tracker | tracker, GUI | `PresenceMessage` |
| `infection` (v2) | person id (the flagged person) | flag | tracker, GUI | `InfectionFlag` |
| `alert` (v2) | client id of the person being alerted | tracker | person, GUI | `ExposureAlert` |

## Task 1: chat

```json
{ "kind": "Message", "senderId": "0f8c...", "username": "Jane",
  "room": "general", "text": "hello", "sentAt": "2026-09-23T04:10:00+00:00" }
```
`kind` is `Message`, `Joined` or `Left`. `senderId` is unique per running app, so an app skips its own messages.

## Task 2: trading

```json
{ "orderId": "3b1e...", "username": "Andrew", "symbol": "XYZ",
  "side": "Buy", "quantity": 100, "price": 10.50, "placedAt": "..." }

{ "tradeId": "9ac2...", "symbol": "XYZ", "buyer": "Andrew", "seller": "Jane",
  "quantity": 100, "price": 10.50, "tradedAt": "..." }
```

\* `book` is ours, not the brief's. After each order the exchange publishes the state of that
stock's book, so the trading window can show orders that are still waiting:

```json
{ "symbol": "XYZ", "lastTradedPrice": 10.00, "asOf": "...",
  "bids": [ { "username": "Jane", "quantity": 150, "price": 10.25 } ],
  "asks": [ { "username": "Andrew", "quantity": 100, "price": 10.50 } ] }
```

Both sides are best price first, at most ten deep.

Matching rules, agreed as a group:

* A buy matches a sell when the buy price is greater than or equal to the sell price.
* Best price first (highest buy, lowest sell), then earliest order first.
* The trade price is the resting order's price, the one already in the book.
* Quantity is fixed at 100 for this assessment, but it stays a field so it can change later.

## Task 3: contact tracing

```json
{ 
  "clientId": "3b1e...", 
  "person": "andrew", 
  "x": 3, 
  "y": 7, 
  "boardSize": 10,
  "movedAt": "2026-09-23T04:00:00+00:00"
}

{ 
  "correlationId": "7d4f...", 
  "person": "andrew", 
  "askedAt": "2026-09-23T04:00:00+00:00"
}

{
  "correlationId": "7d4f...",
  "person": "andrew",
  "answeredAt": "2026-09-23T04:00:00+00:00",
  "contacts": [
    { "person": "jane", "x": 3, "y": 7, "metAt": "2026-09-23T04:00:00+00:00" }
  ]
}
```

* A contact is recorded when two people occupy the same square at the same time. It is recorded
  once, when someone arrives on an occupied square, and for both people.
* Contacts come back newest first.
* `correlationId` lets each query app pick out its own answer from `query-response`.
* `person` keeps itself inside its own board, so nobody walks off the edge. The tracker does not
  clamp: it trusts the positions it receives.
* **Board size travels in every position (v2, FR-07).** In version 1 board size was a convention
  (option A, 3 October). Version 2 replaces that: see [Board size](#board-size-fr-07) below.
* **Duplicate names are renamed.** If two people start with the same identifier, the tracker gives
  the second one `Name-2`. The person's own console still shows the name it was started with, so a
  lookup has to use the resolved name shown by the tracker.

## Version 2: the Assessment 3 extension

Version 2 turns the simulation into a small exposure-notification system. It follows the A2
report: people who stop running are removed (FR-01 to FR-03), a new `flag` command marks someone
as infected (FR-04), the tracker alerts that person's contacts (FR-05), the console and the window
show the alerts (FR-06), and position messages carry the board size (FR-07).

The new topics use the existing `Pbt205.Messaging` library unchanged: three more topic exchanges,
declared the same way as the others. In `Topics.cs` they are `Topics.Presence`,
`Topics.Infection` and `Topics.Alert`.

### Presence (FR-01, FR-02, FR-03)

Topic `presence`, routing key is the person id as started (the same key as `position`).

```json
{
  "kind": "Joined",
  "clientId": "3b1e...",
  "person": "andrew",
  "boardSize": 10,
  "sentAt": "2026-11-20T04:00:00+00:00"
}

{ "kind": "Heartbeat", "clientId": "3b1e...", "person": "andrew", "boardSize": 10, "sentAt": "..." }

{ "kind": "Left", "clientId": "3b1e...", "person": "andrew", "boardSize": 10, "sentAt": "..." }

{
  "kind": "Removed",
  "clientId": "3b1e...",
  "person": "andrew",
  "boardSize": 10,
  "reason": "Expired",
  "sentAt": "2026-11-20T04:00:06+00:00"
}
```

`kind` is `Joined`, `Heartbeat`, `Left` or `Removed`. `reason` is only on `Removed` and is `Left`
or `Expired`; on the other kinds it is left out (or `null`).

| Kind | Sent by | When |
|---|---|---|
| `Joined` | person | Once at start-up, before the first position |
| `Heartbeat` | person | Every 2 seconds, on its own timer, whether or not the person moved |
| `Left` | person | On a clean exit (Ctrl+C), before the connection closes |
| `Removed` | tracker | When the tracker takes someone off the board, for either reason |

Rules:

* **Heartbeats, not moves, keep a person alive.** The tracker removes a person when nothing has
  arrived on `presence` from that `clientId` for **6 seconds** (three missed heartbeats). Positions
  do not reset the timer, so a slow mover (0.2 moves per second, TC-03) is never expired while it
  is still running. This is risk R-06.
* **Leaving is immediate.** On `Left` the tracker removes the person straight away and publishes
  `Removed` with reason `Left`, so they leave the board within 1 second (TC-01).
* **A removed person is never in a new contact (FR-03).** The tracker takes them off their square
  at once. It ignores positions from a `clientId` it does not currently have on the board. A
  removed person who comes back (heartbeats start again) is treated as a new `Joined`.
* **The tracker is the one source of truth for who is on the board.** The window removes a marker
  only on `Removed`, never on `Left` or a missing heartbeat, so the window and the tracker always
  agree. The window can ignore `Joined` and `Heartbeat`.
* **Contact history is kept after removal.** Removing someone takes them off the board, not out
  of the history, so they can still be queried and still be alerted.
* `person` in a `Removed` message is the name the tracker resolved (for example `Jane-2`), matching
  what the tracker shows and what a query must use.
* The tracker publishes `Removed` with the removed person's person id as the routing key and
  ignores its own `Removed` messages.

### Infection (FR-04)

Topic `infection`, routing key is the person being flagged. Published by the new `flag` command,
for example `flag <endpoint> jane` (the same argument order as `query <endpoint> <person-id>`).

```json
{
  "flagId": "c41a...",
  "person": "jane",
  "flaggedBy": "andrew",
  "flaggedAt": "2026-11-20T04:05:00+00:00"
}
```

* `person` is the resolved name shown by the tracker (`Jane-2`, not `Jane`), the same rule as a
  query. Names are matched ignoring case, as the tracker already does.
* `flagId` is new for every run of `flag`. It ties the alerts back to the flag that caused them.
* `flaggedBy` is who ran the command, for the tracker's log. It is free text and can be empty.
* `flag` publishes and exits. It does not wait for a reply, so it cannot tell whether the name was
  known. The tracker logs a warning when it does not know the name and sends no alerts.
* The window also reads `infection`, so it can highlight the infected person (TC-06).
* Flagging the same person again is allowed. It is a new flag, and it alerts everyone in their
  history at that moment, including contacts made since the first flag.

### Alert (FR-05, FR-06)

Topic `alert`, published by the tracker. For each flag the tracker sends **one alert to each
distinct person** in the infected person's contact history, however many times they met (TC-05).

```json
{
  "alertId": "e93b...",
  "flagId": "c41a...",
  "clientId": "9f20...",
  "person": "andrew",
  "infectedPerson": "jane",
  "lastContactAt": "2026-11-20T04:01:30+00:00",
  "x": 3,
  "y": 7,
  "contactCount": 2,
  "alertedAt": "2026-11-20T04:05:00+00:00"
}
```

* **The routing key is the `clientId` of the person being alerted**, written as a lowercase GUID
  with hyphens (`9f20c1d2-...`). Each person console binds to its own `clientId`, so it only gets
  its own alerts. The person id is not used as the key because duplicates are renamed by the
  tracker (`Jane-2`), and the console only knows the name it was started with.
* The window binds with `#`, so it sees every alert and can highlight each exposed person (TC-06).
* `person` is the resolved name of the person being alerted. `lastContactAt`, `x` and `y` are the
  most recent contact with the infected person, and `contactCount` is how many contacts there were.
* Alerts are not transitive. Someone who is alerted is not treated as infected, and their own
  contacts are not alerted unless they are flagged too.
* Alerts are not stored. A person who is not running when the alert is sent (for example after
  being removed) does not get it later. The window and the tracker log still show it. This is a
  known limitation, out of scope for A3.
* Alerts must arrive within 2 seconds of the flag, with 10 people moving once a second (TR-05).

### Board size (FR-07)

* `boardSize` is in every `PositionMessage` and in every `PresenceMessage`. It is the
  `--board-size` the person was started with.
* The tracker takes the board size of the first person to join in a run as the expected size. When
  a later position or presence has a different size, it logs a warning once per person, naming the
  person and both sizes (TC-07). It still tracks that person.
* The window can use `boardSize` to size itself instead of relying on its own setting.
* A version 1 message without `boardSize` reads as `0`, meaning unknown. The tracker does not warn
  on `0`, so a mixed run still works.

### Queues

The exchanges, publish path and JSON settings are unchanged from version 1. TR-06 moves the
tracker to durable named queues with manual acknowledgements so it does not lose messages. That is
a change inside `MessageBus` and the tracker (Jacobo), not to these contracts: publishers do not
change, and other apps keep their own temporary queues.

## Changes in version 2

| Change | Requirement | Affects |
|---|---|---|
| New `presence` topic: `Joined`, `Heartbeat`, `Left` from person, `Removed` from tracker | FR-01, FR-02, FR-03 | person, tracker, window |
| New `infection` topic and `flag` command | FR-04 | flag (new), tracker, window |
| New `alert` topic, keyed by the alerted person's `clientId` | FR-05, FR-06 | tracker, person, window |
| `boardSize` added to `PositionMessage`; tracker warns on a mismatch | FR-07 | person, tracker, window |
| The version 1 "board size is a convention" note replaced | FR-07 | report 3 limitation now closed |
