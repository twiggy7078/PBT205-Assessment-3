using System.Text.RegularExpressions;

namespace Pbt205.Messaging;

/// <summary>
/// A named queue could not be declared because one with that name is already on the broker with
/// different settings (reply 406 PRECONDITION_FAILED), or is held exclusively by another connection
/// (reply 405 RESOURCE_LOCKED). The queue belongs to someone else: the app must not change or
/// delete it, so the fix is another queue name or asking its owner.
/// </summary>
public sealed partial class QueueConflictException : MessageBusException
{
    private QueueConflictException(
        string queueName, ushort replyCode, string? argument, string message, Exception? inner)
        : base(message, inner)
    {
        QueueName = queueName;
        ReplyCode = replyCode;
        Argument = argument;
    }

    /// <summary>The queue the app tried to declare.</summary>
    public string QueueName { get; }

    /// <summary>The AMQP reply code: 406 (different settings) or 405 (in exclusive use).</summary>
    public ushort ReplyCode { get; }

    /// <summary>The setting that differs, for example "x-message-ttl", when the broker said which.</summary>
    public string? Argument { get; }

    /// <summary>Builds the exception, with a one-line message, from the broker's channel close reply.</summary>
    public static QueueConflictException FromBrokerReply(
        string queueName, ushort replyCode, string? replyText, Exception? inner = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueName);
        replyText ??= string.Empty;

        if (replyCode == 405)
        {
            return new QueueConflictException(queueName, replyCode, null,
                $"The queue '{queueName}' on RabbitMQ is in exclusive use by another connection.", inner);
        }

        // e.g. "PRECONDITION_FAILED - inequivalent arg 'x-message-ttl' for queue 'tracker.position' in vhost '/':
        //       received none but current is the value '15000' of type 'signedint'"
        Match match = InequivalentArg().Match(replyText);
        if (!match.Success)
        {
            string detail = string.IsNullOrWhiteSpace(replyText) ? $"reply {replyCode}" : replyText;
            return new QueueConflictException(queueName, replyCode, null,
                $"RabbitMQ already has a queue named '{queueName}' with different settings ({detail}). " +
                "Another app owns that queue.", inner);
        }

        string argument = match.Groups["arg"].Value;
        string current = Describe(match.Groups["current"]);
        string received = Describe(match.Groups["received"]);
        return new QueueConflictException(queueName, replyCode, argument,
            $"RabbitMQ already has a queue named '{queueName}' with different settings: " +
            $"the existing queue has {argument} {current}, this app declares {received}. " +
            "Another app owns that queue.",
            inner);
    }

    // A group that matched "the value 'x'" captured x; one that matched "none" captured nothing.
    private static string Describe(Group group) => group.Success ? $"'{group.Value}'" : "none";

    [GeneratedRegex(
        @"inequivalent arg '(?<arg>[^']+)'.*?received (?:the value '(?<received>[^']*)'|none)" +
        @".*?current is (?:the value '(?<current>[^']*)'|none)",
        RegexOptions.CultureInvariant)]
    private static partial Regex InequivalentArg();
}
