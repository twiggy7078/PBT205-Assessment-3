namespace Pbt205.Tracing.Tests;

public sealed class RemovedClientsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);

    private readonly RemovedClients _removed = new();
    private readonly Guid _client = Guid.NewGuid();

    private PresenceMessage Presence(PresenceKind kind, RemovalReason? reason = null) =>
        new(kind, _client, "Andrew", 10, reason, T0);

    [Theory]
    [InlineData(RemovalReason.Left)]
    [InlineData(RemovalReason.Expired)]
    public void Removed_takes_the_client_off_and_ignores_its_positions(RemovalReason reason)
    {
        Assert.True(_removed.Apply(Presence(PresenceKind.Removed, reason)));
        Assert.True(_removed.IsRemoved(_client));
    }

    [Theory]
    [InlineData(PresenceKind.Joined)]
    [InlineData(PresenceKind.Heartbeat)]
    [InlineData(PresenceKind.Left)]
    public void Only_removed_takes_someone_off(PresenceKind kind)
    {
        Assert.False(_removed.Apply(Presence(kind)));
        Assert.False(_removed.IsRemoved(_client));
    }

    [Fact]
    public void Joined_after_removed_shows_the_client_again()
    {
        _removed.Apply(Presence(PresenceKind.Removed, RemovalReason.Expired));
        _removed.Apply(Presence(PresenceKind.Joined));

        Assert.False(_removed.IsRemoved(_client));
        Assert.Equal(0, _removed.Count);
    }

    [Fact]
    public void Heartbeat_after_removed_does_not_bring_the_client_back()
    {
        _removed.Apply(Presence(PresenceKind.Removed, RemovalReason.Expired));
        _removed.Apply(Presence(PresenceKind.Heartbeat));

        Assert.True(_removed.IsRemoved(_client));
    }

    [Fact]
    public void Other_clients_are_not_affected()
    {
        _removed.Apply(Presence(PresenceKind.Removed, RemovalReason.Left));

        Assert.False(_removed.IsRemoved(Guid.NewGuid()));
    }

    [Fact]
    public void Clear_forgets_everyone()
    {
        _removed.Apply(Presence(PresenceKind.Removed, RemovalReason.Left));
        _removed.Clear();

        Assert.False(_removed.IsRemoved(_client));
    }
}
