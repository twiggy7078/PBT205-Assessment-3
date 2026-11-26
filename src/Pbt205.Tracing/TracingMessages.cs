using System.Diagnostics.CodeAnalysis;
using Pbt205.Messaging;

namespace Pbt205.Tracing;

/// <summary>
///     A person's position, published to the "position" topic. Routing key is the person's name.
///     { "Guid": "", "person": "andrew", "x": 3, "y": 7, "movedAt": "2026-09-23T04:00:00+00:00" }
/// </summary>
public sealed record PositionMessage(Guid ClientId, string Person, int X, int Y, DateTimeOffset MovedAt, int BoardSize = 0);
/// <summary>
///     A request sent to the "query" topic asking who a person has been in contact with.
///     The tracker replies on "query-response" using the same CorrelationId,
///     so each query app only reads its own answer.
/// </summary>
public sealed record ContactQuery(Guid CorrelationId, string Person, DateTimeOffset AskedAt);

/// <summary>A single contact: who, where and when.</summary>
public sealed record Contact(string Person, int X, int Y, DateTimeOffset MetAt);

/// <summary>The tracker's reply on "query-response", contacts in reverse chronological order.</summary>
public sealed record ContactQueryResponse(
    Guid CorrelationId,
    string Person,
    IReadOnlyList<Contact> Contacts,
    DateTimeOffset AnsweredAt);

/// <summary>Contracts v2 (FR-01 to FR-03): what a <see cref="PresenceMessage" /> is saying.</summary>
public enum PresenceKind {
    /// <summary>Sent once by person at start-up, before its first position.</summary>
    Joined,

    /// <summary>Sent by person every 2 seconds on its own timer, whether or not it moved.</summary>
    Heartbeat,

    /// <summary>Sent by person on a clean exit (Ctrl+C), before its connection closes.</summary>
    Left,

    /// <summary>Sent by the tracker when it takes someone off the board, for either <see cref="RemovalReason" />.</summary>
    Removed
}

/// <summary>Why the tracker removed someone. Only set on <see cref="PresenceKind.Removed" />.</summary>
public enum RemovalReason {
    /// <summary>The person sent <see cref="PresenceKind.Left" />, so they were removed straight away.</summary>
    Left,

    /// <summary>Nothing arrived on "presence" from that client for 6 seconds (three missed heartbeats).</summary>
    Expired
}

/// <summary>
///     Contracts v2 (FR-01 to FR-03): published to the "presence" topic. Joined, Heartbeat and Left come
///     from person, Removed comes from the tracker. The routing key is the person id. Heartbeats, not
///     moves, keep a person on the board, and the tracker ignores its own Removed messages.
/// </summary>
/// <param name="ClientId">The person app's client id, the same one it puts in its positions.</param>
/// <param name="Person">
///     The name the person was started with. On Removed it is the name the tracker resolved
///     (for example "Jane-2").
/// </param>
/// <param name="BoardSize">The --board-size the person was started with (FR-07).</param>
/// <param name="Reason">Only set on Removed. Null on the other kinds.</param>
public sealed record PresenceMessage(
    PresenceKind Kind,
    Guid ClientId,
    string Person,
    int BoardSize,
    RemovalReason? Reason,
    DateTimeOffset SentAt);

/// <summary>
///     Contracts v2 (FR-04): marks a person as infected. Published by the flag command to the
///     "infection" topic, routing key is the flagged person's resolved name.
/// </summary>
/// <param name="FlagId">New for every run of flag. Ties the alerts back to the flag that caused them.</param>
/// <param name="Person">The resolved name shown by the tracker (for example "Jane-2").</param>
/// <param name="FlaggedBy">Who ran the command, for the tracker's log. Free text, can be empty.</param>
public sealed record InfectionFlag(Guid FlagId, string Person, string? FlaggedBy, DateTimeOffset FlaggedAt);

/// <summary>
///     Contracts v2 (FR-05): an exposure alert, published by the tracker to the "alert" topic.
///     One per distinct contact of the infected person, per flag. The routing key is the alerted
///     person's <see cref="ClientId" /> (see <see cref="AlertRouting.KeyFor" />).
/// </summary>
/// <param name="Person">The resolved name of the person being alerted.</param>
/// <param name="LastContactAt">When this person last met the infected person. X and Y are where.</param>
/// <param name="ContactCount">How many times they met.</param>
public sealed record ExposureAlert(
    Guid AlertId,
    Guid FlagId,
    Guid ClientId,
    string Person,
    string InfectedPerson,
    DateTimeOffset LastContactAt,
    int X,
    int Y,
    int ContactCount,
    DateTimeOffset AlertedAt);

/// <summary>How alerts are routed on the "alert" topic.</summary>
public static class AlertRouting {
    /// <summary>Binding key that receives every alert (used by the tracing window).</summary>
    public const string Everyone = "#";

    /// <summary>
    ///     The routing key for alerts to one person app: its client id as a lowercase GUID with hyphens.
    ///     A person console binds with this key so it only gets its own alerts.
    /// </summary>
    public static string KeyFor(Guid clientId) {
        return clientId.ToString("D");
    }
}

/// <summary>
///     TR-06: the tracker's durable named queues. They are kept while the tracker is stopped, so
///     positions and flags sent meanwhile wait for it. Non-exclusive, so only one tracker may run at a
///     time: a second one would share the queues and each would see only some of the messages.
///     The names are <c>&lt;prefix&gt;.position.v2</c> and <c>&lt;prefix&gt;.infection.v2</c>. The
///     project prefix and version suffix keep them clear of queues other groups make on a shared
///     broker (one there already had the plain name <c>tracker.position</c>, with other settings).
///     <c>tracker --queue-prefix &lt;name&gt;</c> picks another prefix.
/// </summary>
public static class TrackerQueues {
    public const string DefaultPrefix = "pbt205.tracker";
    public const string Version = "v2";
    public const string Position = DefaultPrefix + ".position." + Version;
    public const string Infection = DefaultPrefix + ".infection." + Version;

    /// <summary>Longest prefix allowed. RabbitMQ queue names are at most 255 bytes.</summary>
    public const int MaxPrefixLength = 200;

    public static string PositionFor(string prefix) {
        return $"{prefix}.position.{Version}";
    }

    public static string InfectionFor(string prefix) {
        return $"{prefix}.infection.{Version}";
    }

    /// <summary>
    ///     A prefix may use letters, digits, '.', '-' and '_', must not start or end with '.', and must
    ///     not start with "amq." (RabbitMQ reserves those names).
    /// </summary>
    public static bool IsValidPrefix(string? prefix, [NotNullWhen(false)] out string? error) {
        error = null;
        if (string.IsNullOrWhiteSpace(prefix)) {
            error = "--queue-prefix needs a name, for example --queue-prefix pbt205.andrew.";
        }
        else if (prefix.Length > MaxPrefixLength) {
            error = $"--queue-prefix is too long ({prefix.Length} characters, at most {MaxPrefixLength}).";
        }
        else if (!prefix.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) {
            error = $"--queue-prefix '{prefix}' may only use letters, digits, '.', '-' and '_'.";
        }
        else if (prefix.StartsWith('.') || prefix.EndsWith('.')) {
            error = $"--queue-prefix '{prefix}' must not start or end with '.'.";
        }
        else if (prefix.StartsWith("amq.", StringComparison.OrdinalIgnoreCase)) {
            error = $"--queue-prefix '{prefix}' must not start with 'amq.': RabbitMQ reserves those names.";
        }

        return error is null;
    }

    /// <summary>
    ///     The tracker's one-line error for a queue it could not declare: what is wrong, and what to do.
    ///     It never offers to delete or change the queue, which belongs to someone else.
    /// </summary>
    public static string DescribeConflict(QueueConflictException conflict) {
        ArgumentNullException.ThrowIfNull(conflict);
        return $"Tracker can't start: {conflict.Message} " +
               $"Run it with --queue-prefix <name> to use other queues, or ask whoever owns '{conflict.QueueName}' about it.";
    }
}
