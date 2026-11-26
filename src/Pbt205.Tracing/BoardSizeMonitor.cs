namespace Pbt205.Tracing;

public sealed class BoardSizeMonitor
{
    private int? _expectedSize;
    private readonly HashSet<Guid> _warnedClients = [];

    public string? Check(Guid clientId, string person, int boardSize)
    {
        // Older messages omit boardSize and are read as zero.
        if (boardSize == 0)
        {
            return null;
        }

        // The first known size establishes the size for this run.
        _expectedSize ??= boardSize;

        if (boardSize == _expectedSize.Value)
        {
            return null;
        }

        // Warn only once for each client, even if it keeps moving.
        if (!_warnedClients.Add(clientId))
        {
            return null;
        }

        return $"Board size mismatch for '{person}' ({clientId}): " +
               $"expected {_expectedSize.Value}, received {boardSize}.";
    }
}