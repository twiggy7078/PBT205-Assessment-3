namespace Pbt205.Tracing;

/// <summary>
///     Short ids for console log lines, so a redelivered message can be told apart from two separate ones
///     and a tracker line can be matched with the query or flag console that caused it.
/// </summary>
public static class LogIds
{
    /// <summary>The first 8 hex characters of the id, e.g. "1a2b3c4d".</summary>
    public static string Short(Guid id) => id.ToString("N")[..8];

    /// <summary>" (redelivered)" when the broker says the message was delivered before, otherwise empty.</summary>
    public static string RedeliveredSuffix(bool redelivered) => redelivered ? " (redelivered)" : string.Empty;
}
