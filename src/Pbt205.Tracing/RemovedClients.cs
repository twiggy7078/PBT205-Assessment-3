namespace Pbt205.Tracing;

/// <summary>
///     Remembers which person apps the tracker has taken off the board, for a window that draws positions.
///     A position can race the tracker's Removed message, so positions from a removed client are ignored
///     until that client sends Joined again. Only Removed takes someone off: Left and missed heartbeats
///     are the tracker's to judge.
/// </summary>
public sealed class RemovedClients
{
    private readonly HashSet<Guid> _removed = [];

    /// <summary>How many removed clients are being remembered.</summary>
    public int Count => _removed.Count;

    /// <summary>
    ///     Records a presence message. Returns true only for Removed, when the caller should take that
    ///     client off the board. Joined forgets the client so its positions are shown again.
    ///     Heartbeat and Left change nothing.
    /// </summary>
    public bool Apply(PresenceMessage presence)
    {
        ArgumentNullException.ThrowIfNull(presence);
        switch (presence.Kind)
        {
            case PresenceKind.Removed:
                _removed.Add(presence.ClientId);
                return true;
            case PresenceKind.Joined:
                _removed.Remove(presence.ClientId);
                return false;
            default:
                return false;
        }
    }

    /// <summary>True when the tracker removed this client and it has not joined again, so its positions are stale.</summary>
    public bool IsRemoved(Guid clientId) => _removed.Contains(clientId);

    /// <summary>Forgets everything, for example on disconnect.</summary>
    public void Clear() => _removed.Clear();
}
