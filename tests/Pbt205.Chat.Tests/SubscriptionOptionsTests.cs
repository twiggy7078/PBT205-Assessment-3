using Pbt205.Messaging;

namespace Pbt205.Chat.Tests;

/// <summary>TR-06: durable queues are opt-in, so chat and trading keep their private auto-ack queues.</summary>
public class SubscriptionOptionsTests
{
    [Fact]
    public void DefaultIsAPrivateAutoAckQueue()
    {
        SubscriptionOptions options = SubscriptionOptions.Private;

        Assert.Null(options.QueueName);
        Assert.False(options.IsDurable);
        Assert.False(options.ManualAck);
    }

    [Fact]
    public void DurableIsNamedWithManualAcks()
    {
        SubscriptionOptions options = SubscriptionOptions.Durable("pbt205.tracker.position.v2");

        Assert.Equal("pbt205.tracker.position.v2", options.QueueName);
        Assert.True(options.IsDurable);
        Assert.True(options.ManualAck);
        Assert.True(options.PrefetchCount > 0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void DurableNeedsAName(string name)
    {
        Assert.Throws<ArgumentException>(() => SubscriptionOptions.Durable(name));
    }
}
