using Pbt205.Messaging;
using Pbt205.Tracing;

namespace Pbt205.Tracing.Tests;

/// <summary>TR-06: the tracker's queue names, the --queue-prefix option and its conflict message.</summary>
public class TrackerQueuesTests {
    [Fact]
    public void DefaultNamesAreProjectPrefixedAndVersioned() {
        // Not "tracker.position": a queue of that name with other settings is already on the shared broker.
        Assert.Equal("pbt205.tracker.position.v2", TrackerQueues.Position);
        Assert.Equal("pbt205.tracker.infection.v2", TrackerQueues.Infection);
        Assert.Equal(TrackerQueues.Position, TrackerQueues.PositionFor(TrackerQueues.DefaultPrefix));
        Assert.Equal(TrackerQueues.Infection, TrackerQueues.InfectionFor(TrackerQueues.DefaultPrefix));
    }

    [Fact]
    public void DefaultsWhenNoFlagsAreGiven() {
        Assert.True(TrackerArguments.TryParse(["100.74.122.113:5672"], out TrackerArguments? parsed, out _));

        Assert.Equal("100.74.122.113:5672", parsed.Endpoint);
        Assert.Equal(ContactHistoryStore.DefaultFileName, parsed.HistoryPath);
        Assert.Equal(TrackerQueues.DefaultPrefix, parsed.QueuePrefix);
        Assert.Equal(TrackerQueues.Position, parsed.PositionQueue);
        Assert.Equal(TrackerQueues.Infection, parsed.InfectionQueue);
    }

    [Theory]
    [InlineData("5672", "--queue-prefix", "pbt205.andrew")]
    [InlineData("5672", "--queue-prefix=pbt205.andrew")]
    public void QueuePrefixChangesBothQueueNames(params string[] args) {
        Assert.True(TrackerArguments.TryParse(args, out TrackerArguments? parsed, out _));

        Assert.Equal("pbt205.andrew", parsed.QueuePrefix);
        Assert.Equal("pbt205.andrew.position.v2", parsed.PositionQueue);
        Assert.Equal("pbt205.andrew.infection.v2", parsed.InfectionQueue);
    }

    [Fact]
    public void FlagsCanComeInAnyOrder() {
        Assert.True(TrackerArguments.TryParse(
            ["--history", "h.json", "--queue-prefix", "team-b", "localhost:5672"], out TrackerArguments? parsed, out _));

        Assert.Equal("localhost:5672", parsed.Endpoint);
        Assert.Equal("h.json", parsed.HistoryPath);
        Assert.Equal("team-b", parsed.QueuePrefix);
    }

    [Fact]
    public void HistoryEqualsFormStillWorks() {
        Assert.True(TrackerArguments.TryParse(["5672", @"--history=C:\x\h.json"], out TrackerArguments? parsed, out _));
        Assert.Equal(@"C:\x\h.json", parsed.HistoryPath);
    }

    [Theory]
    [InlineData("5672", "--queue-prefix")]
    [InlineData("5672", "--queue-prefix=")]
    [InlineData("5672", "--queue-prefix", "has space")]
    [InlineData("5672", "--queue-prefix", "amq.tracker")]
    [InlineData("5672", "--queue-prefix", ".leading")]
    [InlineData("5672", "--queue-prefix", "trailing.")]
    [InlineData("5672", "--queue-prefix", "bad/char")]
    [InlineData("5672", "--history")]
    [InlineData("5672", "--history=")]
    [InlineData("5672", "--unknown")]
    public void RejectsBadFlags(params string[] args) {
        Assert.False(TrackerArguments.TryParse(args, out TrackerArguments? parsed, out string? error));
        Assert.Null(parsed);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void RejectsAPrefixThatIsTooLong() {
        Assert.False(TrackerQueues.IsValidPrefix(new string('a', TrackerQueues.MaxPrefixLength + 1), out string? error));
        Assert.Contains("too long", error);
        Assert.True(TrackerQueues.IsValidPrefix(new string('a', TrackerQueues.MaxPrefixLength), out _));
    }

    [Theory]
    [InlineData]
    [InlineData("5672", "6672")]
    public void NeedsExactlyOneEndpoint(params string[] args) {
        Assert.False(TrackerArguments.TryParse(args, out _, out string? error));
        Assert.Contains("endpoint", error);
    }

    [Fact]
    public void ConflictMessageIsOneActionableLine() {
        QueueConflictException conflict = QueueConflictException.FromBrokerReply(
            TrackerQueues.Position, 406,
            "PRECONDITION_FAILED - inequivalent arg 'x-message-ttl' for queue 'pbt205.tracker.position.v2' " +
            "in vhost '/': received none but current is the value '15000' of type 'signedint'");

        string message = TrackerQueues.DescribeConflict(conflict);

        Assert.DoesNotContain('\n', message);
        Assert.StartsWith("Tracker can't start:", message);
        Assert.Contains("'pbt205.tracker.position.v2'", message);
        Assert.Contains("x-message-ttl", message);
        Assert.Contains("--queue-prefix", message);
        Assert.Contains("ask whoever owns", message);
    }
}
