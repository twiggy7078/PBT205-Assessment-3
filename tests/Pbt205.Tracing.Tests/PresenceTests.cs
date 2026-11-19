namespace Pbt205.Tracing.Tests;

public sealed class PresenceTests {
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 4, 0, 0, TimeSpan.Zero);

    // create impostors
    private readonly ContactTracker _tracker = new();
    private readonly (Guid id, string name) _jacobo = (Guid.NewGuid(), "jacobo");
    private readonly (Guid id, string name) _andrew = (Guid.NewGuid(), "andrew");

    #region PRIVATE HELPERS

    // blatantly stealing this helper from ExposureAlertTests.cs
    private void Move(Guid client, string person, int x, int y, int seconds) =>
        _tracker.TryUpdatePosition(client, person, x, y, T0.AddSeconds(seconds), out _, out _);

    private void InitialisePerson((Guid id, string name) person, (int x, int y) coords, out string assignedname) {
        _tracker.Join(person.id, person.name, T0, out assignedname);
        Move(person.id, person.name, coords.x, coords.y, 0);
    }

    #endregion

    [Fact]
    public void Person_removed_from_board_after_left_message_is_processed_by_tracker() {
        InitialisePerson(_jacobo, (1, 1), out var assignedname);
        Assert.True(_tracker.IsPersonIdOnBoard(assignedname));

        // the actual test
        bool removed = _tracker.TryRemove(_jacobo.id, out var removedName);

        Assert.True(removed);
        Assert.Equal(assignedname, removedName);
        Assert.False(_tracker.IsPersonIdOnBoard(assignedname)); // not on a square
        Assert.False(_tracker.IsPresent(_jacobo.id)); // no longer present
    }

    [Fact]
    public void Person_removed_after_six_seconds_with_no_heartbeat() {
        InitialisePerson(_jacobo, (1, 1), out var assignedName);
        Assert.True(_tracker.IsPersonIdOnBoard(assignedName));

        var priorToList = _tracker.RemoveExpired(T0.AddSeconds(5.9), TimeSpan.FromSeconds(6));
        var removedList = _tracker.RemoveExpired(T0.AddSeconds(6), TimeSpan.FromSeconds(6));

        Assert.Empty(priorToList);
        Assert.Single(removedList);
        Assert.Contains((_jacobo.id, assignedName), removedList);
        Assert.False(_tracker.IsPersonIdOnBoard(assignedName));
        Assert.False(_tracker.IsPresent(_jacobo.id));
    }

    [Fact]
    public void Expired_person_cannot_be_contacted_on_their_old_square() {
        InitialisePerson(_jacobo, (1, 1), out var assignedName);
        Assert.True(_tracker.IsPersonIdOnBoard(assignedName));

        _tracker.RemoveExpired(T0.AddSeconds(6), TimeSpan.FromSeconds(6));
        InitialisePerson(_andrew, (1, 1), out var andrewName); // test for contacts

        Assert.Empty(_tracker.GetContacts(andrewName));
        Assert.False(_tracker.TryUpdatePosition(_jacobo.id, assignedName, 1, 1, T0.AddSeconds(7), out _, out _));
    }

    [Fact]
    public void Position_without_join_starts_the_expiry_timer() {
        Move(_jacobo.id, _jacobo.name, 1, 1, 0); // no Join

        Assert.True(_tracker.IsPresent(_jacobo.id)); // timer started
        Assert.Empty(_tracker.RemoveExpired(T0.AddSeconds(5), TimeSpan.FromSeconds(6)));
        Assert.Contains((_jacobo.id, "jacobo"), _tracker.RemoveExpired(T0.AddSeconds(6), TimeSpan.FromSeconds(6)));
    }

    [Fact]
    public void Moving_does_not_reset_the_expiry_timer() {
        Move(_jacobo.id, _jacobo.name, 1, 1, 0);
        Move(_jacobo.id, _jacobo.name, 2, 1, 2);
        Move(_jacobo.id, _jacobo.name, 3, 1, 4);
        Move(_jacobo.id, _jacobo.name, 4, 1, 5); // moved 1s ago

        Assert.Contains((_jacobo.id, "jacobo"),
            _tracker.RemoveExpired(T0.AddSeconds(6), TimeSpan.FromSeconds(6))); // still expired
    }

    [Fact] // heartbeats every 2 s keep a slow mover (one move per 5 s) on the board
    public void Slow_mover_with_heartbeats_is_never_expired() {
        InitialisePerson(_jacobo, (1, 1), out var name);

        for (var s = 1; s <= 30; s++) {
            if (s % 2 == 0) _tracker.Touch(_jacobo.id, _jacobo.name, T0.AddSeconds(s)); // heartbeat
            if (s % 5 == 0) Move(_jacobo.id, _jacobo.name, 1 + s / 5, 1, s); // slow move

            Assert.Empty(_tracker.RemoveExpired(T0.AddSeconds(s), TimeSpan.FromSeconds(6)));
        }

        Assert.True(_tracker.IsPersonIdOnBoard(name));
    }

    [Fact] // removal takes you off the board, not out of the history
    public void Contact_history_is_kept_after_removal() {
        InitialisePerson(_jacobo, (1, 1), out var jacoboName);
        InitialisePerson(_andrew, (1, 1), out var andrewName); // they meet

        _tracker.TryRemove(_jacobo.id, out _);

        var contact = Assert.Single(_tracker.GetContacts(jacoboName));
        Assert.Equal(andrewName, contact.Person);
        Assert.Single(_tracker.GetContacts(andrewName));
    }

    [Fact] // neither a second Left nor the expiry loop removes them again
    public void Second_TryRemove_returns_false_and_no_later_expiry() {
        InitialisePerson(_jacobo, (1, 1), out _);

        Assert.True(_tracker.TryRemove(_jacobo.id, out _));
        Assert.False(_tracker.TryRemove(_jacobo.id, out _));
        Assert.Empty(_tracker.RemoveExpired(T0.AddSeconds(10), TimeSpan.FromSeconds(6)));
    }

    [Fact]
    public void TryRemove_returns_false_for_unknown_client() {
        Assert.False(_tracker.TryRemove(Guid.NewGuid(), out _));
    }

    [Fact] // a removed person who comes back is treated as a new Joined
    public void Removed_person_rejoins_with_the_same_name_and_can_make_contacts() {
        InitialisePerson(_jacobo, (1, 1), out var firstName);
        _tracker.TryRemove(_jacobo.id, out _);

        _tracker.Touch(_jacobo.id, _jacobo.name, T0.AddSeconds(10)); // heartbeats start again
        Assert.True(_tracker.IsPresent(_jacobo.id));

        InitialisePerson(_andrew, (2, 2), out var andrewName);
        bool moved = _tracker.TryUpdatePosition(_jacobo.id, _jacobo.name, 2, 2, T0.AddSeconds(11),
            out var resolved, out var contacts);

        Assert.True(moved);
        Assert.Equal(firstName, resolved);
        var contact = Assert.Single(contacts);
        Assert.Equal(andrewName, contact.Person);
    }

    [Fact] // a removed person can't create contacts by moving onto someone else's square
    public void Removed_person_moving_onto_someones_square_makes_no_contact() {
        InitialisePerson(_jacobo, (1, 1), out var jacoboName);
        InitialisePerson(_andrew, (2, 2), out var andrewName);
        _tracker.TryRemove(_jacobo.id, out _);

        bool moved = _tracker.TryUpdatePosition(_jacobo.id, _jacobo.name, 2, 2, T0.AddSeconds(1),
            out _, out var contacts);

        Assert.False(moved);
        Assert.Empty(contacts);
        Assert.Empty(_tracker.GetContacts(andrewName));
        Assert.Empty(_tracker.GetContacts(jacoboName));
    }
}