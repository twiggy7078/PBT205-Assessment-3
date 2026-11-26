using System.Diagnostics.CodeAnalysis;

namespace Pbt205.Tracing;

/// <summary>
/// What the user asked the flag command to do, once the arguments have been checked.
/// </summary>
/// <param name="EndpointText">The broker endpoint as typed, for example "5672" or "100.74.122.113:5672".
/// It is parsed later by <c>BrokerEndpoint.TryParse</c>, the same as every other app.</param>
/// <param name="Person">The person to flag, trimmed. Must be the resolved name the tracker shows (for example "Jane-2").</param>
/// <param name="FlaggedBy">Who is running the command. Free text, can be empty.</param>
public sealed record FlagOptions(string EndpointText, string Person, string FlaggedBy);

/// <summary>
/// FR-04: the logic behind the <c>flag</c> command, kept out of Program.cs so it can be unit tested
/// without a broker.
///
/// Usage: <c>flag &lt;endpoint&gt; &lt;person-id&gt; [--by &lt;name&gt;]</c>
///
/// The command publishes one <see cref="InfectionFlag"/> to the "infection" topic and exits.
/// It does not wait for a reply (docs/message-contracts.md, "Infection (FR-04)"), so it cannot know
/// whether the tracker recognises the name. The tracker logs a warning if it does not.
/// </summary>
public static class FlagCommand
{
    public const string Usage = "Usage: flag <endpoint> <person-id> [--by <name>]";

    /// <summary>True when the user asked for help (-h, --help or /?) anywhere in the arguments.</summary>
    public static bool IsHelpRequest(IEnumerable<string> args) =>
        args.Any(a => a is "-h" or "--help" or "/?");

    /// <summary>
    /// Checks the arguments. The first two plain arguments are the endpoint and the person, in the
    /// same order as <c>query &lt;endpoint&gt; &lt;person-id&gt;</c>. <c>--by &lt;name&gt;</c> is optional and
    /// can go anywhere; without it <paramref name="defaultFlaggedBy"/> is used (Program.cs passes the
    /// Windows/macOS login name).
    /// </summary>
    /// <returns>True and the options when the arguments are valid, otherwise false and an error to print.</returns>
    public static bool TryParse(
        IReadOnlyList<string> args,
        string defaultFlaggedBy,
        [NotNullWhen(true)] out FlagOptions? options,
        out string error)
    {
        options = null;
        error = string.Empty;

        var positional = new List<string>();
        string flaggedBy = defaultFlaggedBy?.Trim() ?? string.Empty;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];

            if (arg is "--by")
            {
                // --by needs a value after it. It may be an empty string ("") to send no name.
                if (i + 1 >= args.Count)
                {
                    error = "--by needs a name after it, for example --by jane";
                    return false;
                }

                flaggedBy = args[++i].Trim();
            }
            else if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                error = $"Unknown option '{arg}'. The only option is --by <name>.";
                return false;
            }
            else
            {
                positional.Add(arg);
            }
        }

        if (positional.Count != 2)
        {
            error = "Expected an endpoint and a person identifier.";
            return false;
        }

        string person = positional[1].Trim();
        if (person.Length == 0)
        {
            error = "Person identifier cannot be empty.";
            return false;
        }

        options = new FlagOptions(positional[0].Trim(), person, flaggedBy);
        return true;
    }

    /// <summary>
    /// Builds the message exactly as contracts v2 describes it: a new flagId for every run,
    /// the person as given, who flagged them, and when (UTC).
    /// The id and time are parameters so the tests can check the result.
    /// </summary>
    public static InfectionFlag CreateFlag(FlagOptions options, Guid flagId, DateTimeOffset flaggedAt)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new InfectionFlag(flagId, options.Person, options.FlaggedBy, flaggedAt.ToUniversalTime());
    }

    /// <summary>The routing key on the "infection" topic is the flagged person (contracts v2).</summary>
    public static string RoutingKeyFor(InfectionFlag flag)
    {
        ArgumentNullException.ThrowIfNull(flag);
        return flag.Person;
    }
}
