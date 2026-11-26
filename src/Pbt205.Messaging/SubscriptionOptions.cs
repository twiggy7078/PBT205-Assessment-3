namespace Pbt205.Messaging;

/// <summary>
/// How <see cref="MessageBus.SubscribeAsync{T}(string, string, Func{T, MessageContext, Task}, Action{Exception}?, SubscriptionOptions, CancellationToken)"/>
/// sets up its queue. The default (<see cref="Private"/>) is what every app used before TR-06:
/// a private, server-named, auto-delete queue with automatic acknowledgements.
/// </summary>
public sealed record SubscriptionOptions
{
    /// <summary>A private, server-named, exclusive, auto-delete queue, auto-acknowledged. The default.</summary>
    public static SubscriptionOptions Private { get; } = new();

    /// <summary>
    /// TR-06: a named, durable, non-exclusive queue that is kept while the app is stopped, with manual
    /// acknowledgements. A message is acknowledged only after the handler has finished, so one that
    /// arrives while the app is down, or while it is still being handled when the app stops, is
    /// delivered again on the next start.
    /// </summary>
    /// <param name="queueName">The queue's name, for example "pbt205.tracker.position.v2". Must not be empty.</param>
    public static SubscriptionOptions Durable(string queueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);
        return new SubscriptionOptions { QueueName = queueName, IsDurable = true, ManualAck = true };
    }

    /// <summary>The queue's name, or null for a server-named private queue.</summary>
    public string? QueueName { get; private init; }

    /// <summary>True for a durable, non-exclusive queue that outlives the connection.</summary>
    public bool IsDurable { get; private init; }

    /// <summary>
    /// True to acknowledge each message after the handler returns. A message that can't be read is
    /// rejected without requeue (so it can't loop). A message whose handler throws is requeued once,
    /// and rejected if it fails again.
    /// </summary>
    public bool ManualAck { get; private init; }

    /// <summary>How many unacknowledged messages the broker may send ahead. Only used with <see cref="ManualAck"/>.</summary>
    public ushort PrefetchCount { get; init; } = 50;
}
