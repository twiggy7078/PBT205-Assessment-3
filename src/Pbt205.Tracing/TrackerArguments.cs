using System.Diagnostics.CodeAnalysis;

namespace Pbt205.Tracing;

/// <summary>
///     The tracker's command line: <c>tracker &lt;endpoint&gt; [--history &lt;path&gt;] [--queue-prefix &lt;name&gt;]</c>.
///     Both flags also accept the <c>--flag=value</c> form. Here rather than in Tracker.Cli so it can be tested.
/// </summary>
public sealed record TrackerArguments(string Endpoint, string HistoryPath, string QueuePrefix) {
    private const string HistoryError = "--history needs a file path, for example --history tracker-history.json.";

    public string PositionQueue => TrackerQueues.PositionFor(QueuePrefix);
    public string InfectionQueue => TrackerQueues.InfectionFor(QueuePrefix);

    public static bool TryParse(
        IReadOnlyList<string> args,
        [NotNullWhen(true)] out TrackerArguments? result,
        [NotNullWhen(false)] out string? error) {
        ArgumentNullException.ThrowIfNull(args);
        result = null;
        error = null;

        string historyPath = ContactHistoryStore.DefaultFileName;
        string queuePrefix = TrackerQueues.DefaultPrefix;
        var positional = new List<string>();

        for (var i = 0; i < args.Count; i++) {
            if (IsFlag(args, ref i, "--history", out string? history)) {
                if (string.IsNullOrWhiteSpace(history)) {
                    error = HistoryError;
                    return false;
                }

                historyPath = history;
                continue;
            }

            if (IsFlag(args, ref i, "--queue-prefix", out string? prefix)) {
                if (!TrackerQueues.IsValidPrefix(prefix, out string? prefixError)) {
                    error = prefixError;
                    return false;
                }

                queuePrefix = prefix!;
                continue;
            }

            if (args[i].StartsWith('-')) {
                error = $"Unknown flag '{args[i]}'. The flags are --history <path> and --queue-prefix <name>.";
                return false;
            }

            positional.Add(args[i]);
        }

        if (positional.Count != 1) {
            error = "Expected exactly one middleware endpoint argument.";
            return false;
        }

        result = new TrackerArguments(positional[0], historyPath, queuePrefix);
        return true;
    }

    /// <summary>
    ///     True when <c>args[i]</c> is "--name value" (moving <paramref name="i" /> past the value) or
    ///     "--name=value". <paramref name="value" /> is null when the value is missing.
    /// </summary>
    private static bool IsFlag(IReadOnlyList<string> args, ref int i, string name, out string? value) {
        value = null;
        if (args[i] == name) {
            if (i + 1 < args.Count) value = args[++i];
            return true;
        }

        if (args[i].StartsWith(name + "=", StringComparison.Ordinal)) {
            value = args[i][(name.Length + 1)..];
            return true;
        }

        return false;
    }
}
