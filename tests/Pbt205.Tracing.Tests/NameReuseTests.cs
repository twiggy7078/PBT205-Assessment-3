namespace Pbt205.Tracing.Tests;

/// <summary>
///     A name is taken only while the client holding it is on the board. Someone who stops and
///     restarts their person app (a new client id) gets their name back, with its contact history.
/// </summary>
public sealed class NameReuseTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 4, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Timeout = ContactTracker.DefaultPresenceTimeout;

    private readonly ContactTracker _tracker = new();
    private readonly Guid _jane = Guid.NewGuid();
    private readonly Guid _janeAgain = Guid.NewGuid();
    private readonly Guid _bob = Guid.NewGuid();
    private readonly Guid _chris = Guid.NewGuid();

    private bool Move(ContactTracker tracker, Guid client, string person, int x, int y, double seconds) =>
        tracker.TryUpdatePosition(client, person, x, y, T0.AddSeconds(seconds), out _, out _);

    private bool Move(Guid client, string person, int x, int y, double seconds) =>
        Move(_tracker, client, person, x, y, seconds);

    private string Join(Guid client, string person, double seconds)
    {
        _tracker.Join(client, person, T0.AddSeconds(seconds), out string name);
        return name;
    }

    /// <summary>Jane and Bob join and meet at (1, 1).</summary>
    private void JaneMeetsBob()
    {
        Join(_jane, "Jane", 0);
        Join(_bob, "Bob", 0);
        Move(_jane, "Jane", 1, 1, 1);
        Move(_bob, "Bob", 1, 1, 2);
    }

    [Fact]
    public void Leave_then_rejoin_keeps_the_name_and_the_old_contacts()
    {
        JaneMeetsBob();
        Assert.True(_tracker.TryRemove(_jane, out _));

        Assert.Equal("Jane", Join(_janeAgain, "Jane", 10));
        Join(_chris, "Chris", 10);
        Move(_janeAgain, "Jane", 5, 5, 11);
        Move(_chris, "Chris", 5, 5, 12);

        Assert.Equal(["Chris", "Bob"], _tracker.GetContacts("Jane").Select(c => c.Person));
        Assert.Equal("Jane", Assert.Single(_tracker.GetContacts("Bob")).Person);
        Assert.Equal(3, _tracker.KnownNameCount); // the old client id gave its name away
    }

    [Fact]
    public void Expiry_then_rejoin_keeps_the_name()
    {
        JaneMeetsBob();
        _tracker.Touch(_bob, "Bob", T0.AddSeconds(5)); // Bob stays

        Assert.Contains((_jane, "Jane"), _tracker.RemoveExpired(T0.AddSeconds(6), Timeout));

        Assert.Equal("Jane", Join(_janeAgain, "Jane", 7));
        Assert.Equal("Bob", Assert.Single(_tracker.GetContacts("Jane")).Person);
    }

    [Fact]
    public void Two_present_clients_with_the_same_name_still_get_Name_2()
    {
        Assert.Equal("Jane", Join(_jane, "Jane", 0));
        Assert.Equal("Jane-2", Join(_janeAgain, "Jane", 1));
        Assert.Equal("Jane-2", Join(_janeAgain, "Jane", 2)); // a second Joined keeps the name
    }

    [Fact]
    public void A_position_holder_seen_within_the_timeout_still_blocks_the_name()
    {
        Move(_jane, "Jane", 1, 1, 0); // no Joined yet, but just seen

        Assert.True(_tracker.TryUpdatePosition(_janeAgain, "Jane", 2, 2, T0.AddSeconds(5), out string name, out _));
        Assert.Equal("Jane-2", name);
    }

    [Fact]
    public void Absent_Name_2_is_reused_while_the_plain_name_is_present()
    {
        Join(_jane, "Jane", 0);
        Join(_janeAgain, "Jane", 0); // Jane-2
        _tracker.TryRemove(_janeAgain, out _);

        Assert.Equal("Jane-2", Join(Guid.NewGuid(), "Jane", 5));
    }

    [Fact]
    public void After_RestoreHistory_a_rejoin_gets_the_plain_name_and_its_history()
    {
        JaneMeetsBob();
        var restarted = new ContactTracker();
        restarted.RestoreHistory(_tracker.ExportHistory(T0.AddMinutes(1)));

        restarted.Join(_janeAgain, "jane", T0.AddMinutes(2), out string name); // case does not matter

        Assert.Equal("Jane", name); // the spelling the history already uses
        Assert.Equal("Bob", Assert.Single(restarted.GetContacts("Jane")).Person);
        Assert.False(Move(restarted, _jane, "Jane", 3, 3, 125)); // the old client id is gone
    }

    [Fact]
    public void A_flag_after_a_rejoin_alerts_the_new_client_id()
    {
        JaneMeetsBob();
        _tracker.TryRemove(_bob, out _);
        Guid bobAgain = Guid.NewGuid();
        Assert.Equal("Bob", Join(bobAgain, "Bob", 10));

        bool known = _tracker.TryCreateAlerts(
            new InfectionFlag(Guid.NewGuid(), "Jane", "test", T0.AddMinutes(1)), T0.AddMinutes(1),
            out _, out IReadOnlyList<ExposureAlert> alerts);

        Assert.True(known);
        ExposureAlert alert = Assert.Single(alerts);
        Assert.Equal("Bob", alert.Person);
        Assert.Equal(bobAgain, alert.ClientId);
    }

    [Fact]
    public void A_late_position_from_a_replaced_client_is_ignored()
    {
        JaneMeetsBob();
        _tracker.TryRemove(_jane, out _);
        Join(_janeAgain, "Jane", 10);
        Move(_janeAgain, "Jane", 4, 4, 11);
        long revision = _tracker.HistoryRevision;

        bool moved = _tracker.TryUpdatePosition(_jane, "Jane", 1, 1, T0.AddSeconds(12), out string name,
            out IReadOnlyList<Contact> contacts);

        Assert.False(moved);
        Assert.Equal("Jane", name);
        Assert.Empty(contacts);
        Assert.False(_tracker.IsPresent(_jane));
        Assert.Equal(2, _tracker.KnownNameCount); // Jane and Bob: it did not get Jane-2 either
        Assert.Equal(revision, _tracker.HistoryRevision);
        Assert.Single(_tracker.GetContacts("Bob")); // Bob still at (1, 1), no new contact
    }

    [Fact]
    public void A_replaced_client_that_comes_back_while_the_name_is_in_use_gets_Name_2()
    {
        Join(_jane, "Jane", 0);
        _tracker.TryRemove(_jane, out _);
        Join(_janeAgain, "Jane", 5);

        Assert.Equal("Jane-2", Join(_jane, "Jane", 6)); // its heartbeats started again
    }

    [Fact]
    public void Replayed_old_positions_after_a_restart_do_not_keep_the_name_from_the_rejoining_person()
    {
        JaneMeetsBob();
        var restarted = new ContactTracker();
        restarted.RestoreHistory(_tracker.ExportHistory(T0.AddMinutes(1)));

        // the durable queue replays the old client's last move, then the real Jane rejoins later
        Assert.True(Move(restarted, _jane, "Jane", 2, 2, 3));
        restarted.Join(_janeAgain, "Jane", T0.AddMinutes(2), out string name);

        Assert.Equal("Jane", name);
        Assert.False(restarted.IsPresent(_jane));
        Assert.False(Move(restarted, _jane, "Jane", 3, 3, 4)); // more replays are ignored
        Assert.Contains((_jane, "Jane"), restarted.RemoveExpired(T0.AddMinutes(2), Timeout)); // announced once
        Assert.Empty(restarted.RemoveExpired(T0.AddMinutes(2), Timeout));
    }

    [Fact]
    public void Taking_over_a_name_changes_the_history_revision()
    {
        Join(_jane, "Jane", 0);
        _tracker.TryRemove(_jane, out _);
        long before = _tracker.HistoryRevision;

        Join(_janeAgain, "Jane", 5);

        Assert.True(_tracker.HistoryRevision > before);
        Assert.Equal(_janeAgain, _tracker.ExportHistory(T0).People.Single(p => p.Person == "Jane").ClientId);
    }
}
