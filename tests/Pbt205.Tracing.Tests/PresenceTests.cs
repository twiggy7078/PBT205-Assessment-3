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
        Assert.False(_tracker.IsHeartbeatPresent(_jacobo.id)); // no longer present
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
        Assert.False(_tracker.IsHeartbeatPresent(_jacobo.id));
        
    }

    [Fact]
    public void Expired_person_cannot_be_contacted_on_their_old_square() {
        InitialisePerson(_jacobo, (1, 1), out var assignedname);
        Assert.True(_tracker.IsPersonIdOnBoard(assignedname));

        _tracker.RemoveExpired(T0.AddSeconds(6), TimeSpan.FromSeconds(6));
        InitialisePerson(_andrew, (1, 1), out var andrewName); // test for contacts
        
        Assert.Empty(_tracker.GetContacts(andrewName));
        Assert.False(_tracker.TryUpdatePosition(_jacobo.id, assignedname, 1, 1, T0.AddSeconds(7), out _, out _));
    }
}