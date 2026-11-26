// Task 3: tracks positions and answers contact queries.
//
// Usage: tracker <endpoint> [--history <path>]
//
// FR-08, TR-06: contact history (and the names given to client ids) is saved to a JSON file after
// every change and loaded on start. Positions and infection flags come from durable named queues
// with manual acknowledgements, so ones sent while the tracker is restarting are not lost.

using System.Text;
using Pbt205.Messaging;
using Pbt205.Tracing;


Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

if (args.Any(a => a is "-h" or "--help" or "/?")) {
    PrintUsage();
    return 0;
}

// Parse and validate arguments
if (!TryParseArguments(args, out string endpointText, out string historyPath, out string? argumentError)) {
    Console.Error.WriteLine(argumentError);
    PrintUsage();
    return 1;
}

// Validate the endpoint format using BrokerEndpoint.TryParse
if (!BrokerEndpoint.TryParse(endpointText, out BrokerEndpoint? endpoint, out string endpointError)) {
    Console.Error.WriteLine(endpointError);
    return 1;
}

// Retrieve credentials and connect
BrokerCredentials? credentials = BrokerCredentials.FromEnvironmentOrPrompt();
if (credentials is null) {
    Console.Error.WriteLine(
        $"No RabbitMQ login. Set {BrokerCredentials.UserVariable} and {BrokerCredentials.PasswordVariable}, " +
        "or run the app in a console so it can ask.");
    return 1;
}

var tracker = new ContactTracker();
var boardSizes = new BoardSizeMonitor();
var stateLock = new SemaphoreSlim(1, 1);

// FR-08: load the saved contact history. Nobody is put back on the board: people re-join through presence.
var historyStore = new ContactHistoryStore(historyPath);
try {
    HistoryLoadResult loaded = historyStore.Load();
    if (loaded.Warning is not null) Console.WriteLine($"! WARNING: {loaded.Warning}");
    if (loaded.Snapshot is not null) tracker.RestoreHistory(loaded.Snapshot);

    var (people, records) = tracker.HistoryCounts;
    if (loaded.Snapshot is null && loaded.Warning is null)
        Console.WriteLine($"* History file: {historyStore.Path} (none yet, starting empty).");
    else if (loaded.Snapshot is not null)
        Console.WriteLine($"* Loaded history from {historyStore.Path}: {records} contact record(s) for {people} person(s), " +
          $"{tracker.KnownNameCount} known name(s), saved {loaded.Snapshot.SavedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}.");
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
    Console.Error.WriteLine($"Could not open the history file {historyStore.Path}: {ex.Message}");
    return 1;
}

// Called inside stateLock after anything that may have changed the history. A failed save is logged,
// not thrown: the change is still in memory and the next successful save writes it.
void SaveHistory() {
    try {
        historyStore.SaveIfChanged(tracker, DateTimeOffset.UtcNow);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
        Console.Error.WriteLine($"HISTORY ERROR: could not save {historyStore.Path}: {ex.Message}");
    }
}

using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => {
    e.Cancel = true;
    shutdown.Cancel();
};

try {
    await using MessageBus bus = await MessageBus.ConnectAsync(endpoint, credentials, "tracker", shutdown.Token);
    bus.StatusChanged += message => Console.WriteLine($"* {message}");

    #region SUBSCRIPTIONS

    // Subscribe to position updates from all connections.
    // TR-06: durable named queue, acknowledged only after the move is handled and the history saved.
    await bus.SubscribeAsync<PositionMessage>(
        Topics.Position,
        "#",
        async (posMsg, ctx) => {
            await stateLock.WaitAsync(shutdown.Token).ConfigureAwait(false);
            try {
                // try to update position
                if (tracker.TryUpdatePosition(posMsg.ClientId, posMsg.Person, posMsg.X, posMsg.Y, posMsg.MovedAt,
                        out var resolvedName, out var contactsMade)) { // only update if they did move
                    Console.WriteLine($"> POSITION: {resolvedName} at [{posMsg.X}, {posMsg.Y}]");
                    foreach (var c in contactsMade) {
                        Console.WriteLine($"  > CONTACT: {resolvedName} met {c.Person} at ({c.X}, {c.Y})");
                    }
                }

                string? warning = boardSizes.Check(
                    posMsg.ClientId,
                    resolvedName,
                    posMsg.BoardSize);

                if (warning is not null)
                {
                    Console.WriteLine($"! WARNING: {warning}");
                }

                SaveHistory();
            }
            finally {
                stateLock.Release();
            }
        },
        ex => Console.Error.WriteLine($"POSITION ERROR: {ex.Message}"),
        SubscriptionOptions.Durable(TrackerQueues.Position),
        shutdown.Token);

    // also subscribe to query requests
    await bus.SubscribeAsync<ContactQuery>(
        Topics.Query,
        "#",
        async (query, ctx) => {
            IReadOnlyList<Contact> contacts;
            await stateLock.WaitAsync(shutdown.Token).ConfigureAwait(false);
            try {
                contacts = tracker.GetContacts(query.Person);
            }
            finally {
                stateLock.Release();
            }

            var response = new ContactQueryResponse(
                query.CorrelationId,
                query.Person,
                contacts,
                DateTimeOffset.UtcNow);

            await bus.PublishAsync(
                Topics.QueryResponse,
                query.Person,
                response,
                shutdown.Token).ConfigureAwait(false);

            Console.WriteLine($"* Query for '{query.Person}' answered with {contacts.Count} contact(s).");
        },
        ex => Console.Error.WriteLine($"QUERY ERROR: {ex.Message}"),
        shutdown.Token);

    // subscribe to any presence messages
    await bus.SubscribeAsync<PresenceMessage>(
        Topics.Presence,
        "#",
        async (flag, ctx) => {
            (bool left, string? name) leftState = (false, null); // for use outside state lock

            await stateLock.WaitAsync(shutdown.Token).ConfigureAwait(false);
            try {
                switch (flag.Kind) {
                    case PresenceKind.Heartbeat or PresenceKind.Joined:
                        tracker.Touch(flag.ClientId, flag.Person, DateTimeOffset.UtcNow);
                        SaveHistory(); // a first Joined gives a client id its name
                        break;
                    case PresenceKind.Left:
                        leftState.left = tracker.TryRemove(flag.ClientId, out leftState.name);
                        break;
                    case PresenceKind.Removed:
                        // ignored - don't need to react the above message
                        break;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }
            finally {
                stateLock.Release();
            }

            if (leftState.left) {
                // make new removed message for others to subscribe to
                var message = new PresenceMessage(
                    PresenceKind.Removed, // ignore this kind below
                    flag.ClientId,
                    leftState.name!,
                    flag.BoardSize,
                    RemovalReason.Left,
                    DateTimeOffset.UtcNow
                );

                await bus.PublishAsync(
                    Topics.Presence,
                    ctx.RoutingKey,
                    message,
                    shutdown.Token).ConfigureAwait(false);

                Console.WriteLine($"* REMOVED: '{leftState.name!}'.");
            }
        },
        ex => Console.Error.WriteLine($"PRESENCE ERROR: {ex.Message}"),
        shutdown.Token);

    // FR-05: when someone is flagged as infected, alert every distinct person in their contact history.
    await bus.SubscribeAsync<InfectionFlag>(
        Topics.Infection,
        "#",
        async (flag, ctx) => {
            bool known;
            string infectedPerson;
            IReadOnlyList<ExposureAlert> alerts;
            await stateLock.WaitAsync(shutdown.Token).ConfigureAwait(false);
            try {
                known = tracker.TryCreateAlerts(flag, DateTimeOffset.UtcNow, out infectedPerson, out alerts);
            }
            finally {
                stateLock.Release();
            }

            string by = string.IsNullOrWhiteSpace(flag.FlaggedBy) ? string.Empty : $" by {flag.FlaggedBy}";
            if (!known) {
                Console.WriteLine(
                    $"! WARNING: '{flag.Person}' was flagged{by} but the tracker does not know that name. No alerts sent.");
                return;
            }

            Console.WriteLine($"! INFECTION: {infectedPerson} flagged{by}. Alerting {alerts.Count} contact(s).");
            foreach (ExposureAlert alert in alerts) {
                await bus.PublishAsync(Topics.Alert, AlertRouting.KeyFor(alert.ClientId), alert, shutdown.Token)
                    .ConfigureAwait(false);
                Console.WriteLine(
                    $"  ! ALERT: {alert.Person} met {infectedPerson} {alert.ContactCount} time(s), " +
                    $"last at ({alert.X}, {alert.Y}) {alert.LastContactAt.ToLocalTime():HH:mm:ss}");
            }
        },
        ex => Console.Error.WriteLine($"INFECTION ERROR: {ex.Message}"),
        SubscriptionOptions.Durable(TrackerQueues.Infection), // TR-06: a flag sent while the tracker is down waits
        shutdown.Token);

    #endregion

    PeriodicTimer expiryTimer = new(TimeSpan.FromSeconds(1));
    _ = Task.Run(async () => {
        while (await expiryTimer.WaitForNextTickAsync(shutdown.Token).ConfigureAwait(false)) {
            IReadOnlyList<(Guid ClientId, string Person)> expired;
            await stateLock.WaitAsync(shutdown.Token).ConfigureAwait(false);
            try {
                expired = tracker.RemoveExpired(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(6));
            }
            finally {
                stateLock.Release();
            }

            foreach (var (clientId, person) in expired) {
                try {
                    var removed = new PresenceMessage(
                        PresenceKind.Removed, clientId, person,
                        BoardSize: 0, // "unknown" until task 2 stores it
                        RemovalReason.Expired, DateTimeOffset.UtcNow);

                    await bus.PublishAsync(Topics.Presence, person, removed, shutdown.Token).ConfigureAwait(false);
                    Console.WriteLine($"* REMOVED: {person} (expired, no heartbeat for 6s)");
                }
                catch (Exception ex) when (ex is not OperationCanceledException) {
                    // e.g. connection down: log it and keep the loop alive
                    Console.Error.WriteLine($"EXPIRY ERROR: {ex.Message}");
                }
            }
        }
    });

    Console.WriteLine($"* Tracker active. Waiting for positions, queries and infection flags...");
    Console.WriteLine("* Press Ctrl+C to stop.");

    await Task.Delay(Timeout.Infinite, shutdown.Token);
    return 0;
}
catch (OperationCanceledException) {
    Console.WriteLine("* Tracker stopped.");
    return 0;
}
catch (MessageBusException ex) {
    Console.Error.WriteLine(ex.Message);
    return 2;
}

static bool TryParseArguments(
    string[] args,
    out string endpointText,
    out string historyPath,
    [System.Diagnostics.CodeAnalysis.NotNullWhen(false)]
    out string? error) {
    endpointText = string.Empty;
    historyPath = ContactHistoryStore.DefaultFileName;
    error = null;

    var positional = new List<string>();

    for (var i = 0; i < args.Length; i++) {
        var arg = args[i];
        if (arg is "--history") {
            if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1])) {
                error = "--history needs a file path, for example --history tracker-history.json.";
                return false;
            }

            historyPath = args[++i];
            continue;
        }

        if (arg.StartsWith("--history=", StringComparison.Ordinal)) {
            historyPath = arg["--history=".Length..];
            if (string.IsNullOrWhiteSpace(historyPath)) {
                error = "--history needs a file path, for example --history tracker-history.json.";
                return false;
            }

            continue;
        }

        if (arg.StartsWith('-')) {
            error = $"Unknown flag '{arg}'. The only flag is --history <path>.";
            return false;
        }

        positional.Add(arg);
    }

    if (positional.Count != 1) {
        error = "Expected exactly one middleware endpoint argument.";
        return false;
    }

    endpointText = positional[0];
    return true;
}

static void PrintUsage() {
    Console.WriteLine("""

                      Usage: tracker <endpoint> [--history <path>]

                        <endpoint>          RabbitMQ endpoint: 5672, host:5672 or amqp://host:5672
                        --history <path>    Contact history file, kept across restarts (FR-08).
                                            Default: tracker-history.json in the current folder.

                      Run only one tracker at a time: it reads positions and flags from the
                      shared durable queues tracker.position and tracker.infection (TR-06).

                      RabbitMQ login: set PBT205_RABBITMQ_USER and PBT205_RABBITMQ_PASSWORD,
                      or the app will ask for them.

                      Example: tracker 100.74.122.113:5672
                      """);
}