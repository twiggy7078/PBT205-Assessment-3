namespace Pbt205.Tracing.Tests;

/// <summary>Regression coverage for the tracking and query behaviour inherited from A1.</summary>
public sealed class ContactTrackerTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 18, 0, 0, 0, TimeSpan.Zero);
    private readonly ContactTracker _tracker = new();
    private readonly Guid _a = Guid.NewGuid();
    private readonly Guid _b = Guid.NewGuid();
    private readonly Guid _c = Guid.NewGuid();

    private string Move(Guid client, string name, int x, int y, int seconds = 0)
    {
        _tracker.TryUpdatePosition(client, name, x, y, Start.AddSeconds(seconds), out string resolved, out _);
        return resolved;
    }

    [Fact]
    public void Query_for_unknown_person_returns_empty_history() =>
        Assert.Empty(_tracker.GetContacts("unknown"));

    [Fact]
    public void Known_person_alone_has_no_contacts()
    {
        Move(_a, "A", 1, 1);
        Assert.Empty(_tracker.GetContacts("A"));
    }

    [Fact]
    public void Arrival_on_occupied_square_records_contact_for_both_people()
    {
        Move(_a, "A", 1, 2);
        bool changed = _tracker.TryUpdatePosition(_b, "B", 1, 2, Start.AddSeconds(1), out _, out var made);

        Assert.True(changed);
        Assert.Equal(new Contact("A", 1, 2, Start.AddSeconds(1)), Assert.Single(made));
        Assert.Equal(new Contact("B", 1, 2, Start.AddSeconds(1)), Assert.Single(_tracker.GetContacts("A")));
        Assert.Equal(new Contact("A", 1, 2, Start.AddSeconds(1)), Assert.Single(_tracker.GetContacts("B")));
    }

    [Fact]
    public void People_on_different_squares_do_not_make_contact()
    {
        Move(_a, "A", 1, 1);
        Move(_b, "B", 1, 2);
        Assert.Empty(_tracker.GetContacts("A"));
        Assert.Empty(_tracker.GetContacts("B"));
    }

    [Fact]
    public void Repeated_position_does_not_record_another_contact()
    {
        Move(_a, "A", 1, 1);
        Move(_b, "B", 1, 1, 1);
        bool changed = _tracker.TryUpdatePosition(_b, "B", 1, 1, Start.AddSeconds(2), out _, out var made);

        Assert.False(changed);
        Assert.Empty(made);
        Assert.Single(_tracker.GetContacts("A"));
        Assert.Single(_tracker.GetContacts("B"));
    }

    [Fact]
    public void Moving_away_vacates_old_square()
    {
        Move(_a, "A", 1, 1);
        Move(_a, "A", 2, 2, 1);
        Move(_b, "B", 1, 1, 2);
        Assert.Empty(_tracker.GetContacts("A"));
        Assert.Empty(_tracker.GetContacts("B"));
    }

    [Fact]
    public void Returning_to_occupied_square_records_a_new_contact()
    {
        Move(_a, "A", 1, 1);
        Move(_b, "B", 1, 1, 1);
        Move(_b, "B", 2, 2, 2);
        Move(_b, "B", 1, 1, 3);

        Assert.Equal(new[] { Start.AddSeconds(3), Start.AddSeconds(1) },
            _tracker.GetContacts("A").Select(c => c.MetAt));
        Assert.Equal(2, _tracker.GetContacts("B").Count);
    }

    [Fact]
    public void Arrival_records_contact_with_every_existing_occupant()
    {
        Move(_a, "A", 1, 1);
        Move(_b, "B", 1, 1, 1);
        _tracker.TryUpdatePosition(_c, "C", 1, 1, Start.AddSeconds(2), out _, out var made);

        Assert.Equal(new[] { "A", "B" }, made.Select(c => c.Person).Order());
        Assert.Equal(new[] { "A", "B" }, _tracker.GetContacts("C").Select(c => c.Person).Order());
        Assert.Equal(2, _tracker.GetContacts("A").Count);
        Assert.Equal(2, _tracker.GetContacts("B").Count);
    }

    [Fact]
    public void History_is_sorted_by_contact_time_even_when_updates_arrive_out_of_order()
    {
        Move(_a, "A", 1, 1);
        Move(_b, "B", 1, 1, 20);
        Move(_b, "B", 2, 2, 21);
        Move(_c, "C", 1, 1, 10);

        Assert.Equal(new[] { "B", "C" }, _tracker.GetContacts("A").Select(c => c.Person));
    }

    [Fact]
    public void History_lookup_ignores_name_case()
    {
        Move(_a, "Alice", 1, 1);
        Move(_b, "Bob", 1, 1, 1);
        Assert.Equal("Bob", Assert.Single(_tracker.GetContacts("ALICE")).Person);
    }

    [Fact]
    public void Duplicate_names_receive_distinct_resolved_names()
    {
        Assert.Equal("Jane", Move(_a, "Jane", 1, 1));
        Assert.Equal("Jane-2", Move(_b, "Jane", 2, 2));
        Assert.Equal("Jane-3", Move(_c, "Jane", 3, 3));
    }

    [Fact]
    public void Duplicate_name_detection_ignores_case()
    {
        Move(_a, "Jane", 1, 1);
        Assert.Equal("jane-2", Move(_b, "jane", 2, 2));
    }

    [Fact]
    public void Name_resolution_skips_an_already_used_suffix()
    {
        Move(_a, "Jane", 1, 1);
        Move(_b, "Jane-2", 2, 2);
        Assert.Equal("Jane-3", Move(_c, "Jane", 3, 3));
    }

    [Fact]
    public void Existing_client_keeps_resolved_name_when_requested_name_changes()
    {
        Move(_a, "Jane", 1, 1);

        Assert.Equal("Jane", Move(_a, "Other", 2, 2));
        Assert.True(_tracker.IsPersonIdOnBoard("Jane"));
        Assert.False(_tracker.IsPersonIdOnBoard("Other"));

        Assert.True(_tracker.TryRemove(_a, out var removedName));
        Assert.Equal("Jane", removedName);
        Assert.False(_tracker.IsPersonIdOnBoard("Jane"));
    }

    [Fact]
    public void Duplicate_names_have_separate_histories()
    {
        Move(_a, "Jane", 1, 1);
        Move(_b, "Jane", 2, 2);
        Move(_c, "Chris", 2, 2, 1);

        Assert.Empty(_tracker.GetContacts("Jane"));
        Assert.Equal("Chris", Assert.Single(_tracker.GetContacts("Jane-2")).Person);
        Assert.Equal("Jane-2", Assert.Single(_tracker.GetContacts("Chris")).Person);
    }

    [Fact]
    public void A_returned_history_is_a_snapshot_not_a_live_collection()
    {
        Move(_a, "A", 1, 1);
        Move(_b, "B", 1, 1, 1);
        var snapshot = _tracker.GetContacts("A");
        Move(_c, "C", 1, 1, 2);

        Assert.Single(snapshot);
        Assert.Equal(2, _tracker.GetContacts("A").Count);
    }

    [Fact]
    public void Removing_one_duplicate_preserves_the_other_with_case_insensitive_lookup()
    {
        Move(_a, "Jane", 1, 1);
        Move(_b, "Jane", 2, 2);

        Assert.True(_tracker.IsPersonIdOnBoard("JANE"));
        Assert.True(_tracker.IsPersonIdOnBoard("JANE-2"));

        Assert.True(_tracker.TryRemove(_a, out var removedName));
        Assert.Equal("Jane", removedName);

        Assert.False(_tracker.IsPersonIdOnBoard("JANE"));
        Assert.True(_tracker.IsPersonIdOnBoard("JANE-2"));
        Assert.True(_tracker.IsPresent(_b));
    }

    [Fact]
    public void Unknown_name_is_not_on_the_board() =>
        Assert.False(_tracker.IsPersonIdOnBoard("unknown"));
}
