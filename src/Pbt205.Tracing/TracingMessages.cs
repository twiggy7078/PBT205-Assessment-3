namespace Pbt205.Tracing;

/// <summary>
/// A person's position, published to the "position" topic. Routing key is the person's name.
/// { "Guid": "", "person": "andrew", "x": 3, "y": 7, "movedAt": "2026-09-23T04:00:00+00:00" }
/// </summary>
public sealed record PositionMessage(Guid ClientId, string Person, int X, int Y, DateTimeOffset MovedAt, int BoardSize = 0);
/// <summary>
/// A request sent to the "query" topic asking who a person has been in contact with.
/// The tracker replies on "query-response" using the same CorrelationId,
/// so each query app only reads its own answer.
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

/// <summary>
/// Contracts v2 (FR-04): marks a person as infected. Published by the flag command to the
/// "infection" topic, routing key is the flagged person's resolved name.
/// </summary>
/// <param name="FlagId">New for every run of flag. Ties the alerts back to the flag that caused them.</param>
/// <param name="Person">The resolved name shown by the tracker (for example "Jane-2").</param>
/// <param name="FlaggedBy">Who ran the command, for the tracker's log. Free text, can be empty.</param>
public sealed record InfectionFlag(Guid FlagId, string Person, string? FlaggedBy, DateTimeOffset FlaggedAt);

/// <summary>
/// Contracts v2 (FR-05): an exposure alert, published by the tracker to the "alert" topic.
/// One per distinct contact of the infected person, per flag. The routing key is the alerted
/// person's <see cref="ClientId"/> (see <see cref="AlertRouting.KeyFor"/>).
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
public static class AlertRouting
{
    /// <summary>Binding key that receives every alert (used by the tracing window).</summary>
    public const string Everyone = "#";

    /// <summary>
    /// The routing key for alerts to one person app: its client id as a lowercase GUID with hyphens.
    /// A person console binds with this key so it only gets its own alerts.
    /// </summary>
    public static string KeyFor(Guid clientId) => clientId.ToString("D");
}
