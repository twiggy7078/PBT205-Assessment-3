using Pbt205.Messaging;

namespace Pbt205.Chat.Tests;

/// <summary>
/// A durable queue that already exists on the broker with other settings is reported in one line,
/// naming the queue and the setting, instead of an unhandled 406.
/// </summary>
public class QueueConflictExceptionTests
{
    // The reply the shared broker gave for the tracker's first queue name.
    private const string TtlReply =
        "PRECONDITION_FAILED - inequivalent arg 'x-message-ttl' for queue 'tracker.position' in vhost '/': " +
        "received none but current is the value '15000' of type 'signedint'";

    [Fact]
    public void NamesTheQueueAndTheConflictingArgument()
    {
        QueueConflictException ex = QueueConflictException.FromBrokerReply("tracker.position", 406, TtlReply);

        Assert.Equal("tracker.position", ex.QueueName);
        Assert.Equal(406, ex.ReplyCode);
        Assert.Equal("x-message-ttl", ex.Argument);
        Assert.Equal(
            "RabbitMQ already has a queue named 'tracker.position' with different settings: " +
            "the existing queue has x-message-ttl '15000', this app declares none. Another app owns that queue.",
            ex.Message);
        Assert.DoesNotContain('\n', ex.Message);
    }

    [Fact]
    public void ReportsAValueTheExistingQueueDoesNotHave()
    {
        const string reply =
            "PRECONDITION_FAILED - inequivalent arg 'x-max-length' for queue 'q' in vhost '/': " +
            "received the value '10' of type 'long' but current is none";

        QueueConflictException ex = QueueConflictException.FromBrokerReply("q", 406, reply);

        Assert.Equal("x-max-length", ex.Argument);
        Assert.Contains("the existing queue has x-max-length none, this app declares '10'", ex.Message);
    }

    [Fact]
    public void KeepsAnUnrecognisedReplyText()
    {
        QueueConflictException ex = QueueConflictException.FromBrokerReply("q", 406, "PRECONDITION_FAILED - something new");

        Assert.Null(ex.Argument);
        Assert.Contains("'q'", ex.Message);
        Assert.Contains("something new", ex.Message);
    }

    [Fact]
    public void ExclusiveUseIsReportedToo()
    {
        QueueConflictException ex = QueueConflictException.FromBrokerReply(
            "q", 405, "RESOURCE_LOCKED - cannot obtain exclusive access to locked queue 'q' in vhost '/'");

        Assert.Equal(405, ex.ReplyCode);
        Assert.Null(ex.Argument);
        Assert.Contains("exclusive use by another connection", ex.Message);
    }

    [Fact]
    public void IsAMessageBusException()
    {
        // So an app that only catches MessageBusException still prints the message rather than crashing.
        Assert.IsAssignableFrom<MessageBusException>(QueueConflictException.FromBrokerReply("q", 406, TtlReply));
    }
}
