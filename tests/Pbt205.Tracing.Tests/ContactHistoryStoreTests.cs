namespace Pbt205.Tracing.Tests;

/// <summary>FR-08, TR-06: contact history survives a tracker restart, via a JSON file. No broker needed.</summary>
public sealed class ContactHistoryStoreTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 26, 4, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "pbt205-history-" + Guid.NewGuid().ToString("N"));
    private readonly Guid _jane = Guid.NewGuid();
    private readonly Guid _andrew = Guid.NewGuid();
    private readonly Guid _angelo = Guid.NewGuid();

    private string HistoryFile => Path.Combine(_folder, "tracker-history.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static void Move(ContactTracker tracker, Guid client, string person, int x, int y, int seconds) =>
        tracker.TryUpdatePosition(client, person, x, y, T0.AddSeconds(seconds), out _, out _);

    /// <summary>jane meets andrew at (1,1), then angelo meets jane at (2,2) later.</summary>
    private ContactTracker TrackerWithContacts()
    {
        var tracker = new ContactTracker();
        Move(tracker, _jane, "jane", 1, 1, 0);
        Move(tracker, _andrew, "andrew", 1, 1, 1);
        Move(tracker, _jane, "jane", 2, 2, 2);
        Move(tracker, _angelo, "angelo", 2, 2, 3);
        return tracker;
    }

    /// <summary>Saves <paramref name="before"/>, then loads the file into a new tracker, as a restart does.</summary>
    private ContactTracker Restart(ContactTracker before)
    {
        new ContactHistoryStore(HistoryFile).Save(before.ExportHistory(T0.AddMinutes(1)));

        HistoryLoadResult loaded = new ContactHistoryStore(HistoryFile).Load();
        Assert.Null(loaded.Warning);
        Assert.NotNull(loaded.Snapshot);

        var after = new ContactTracker();
        after.RestoreHistory(loaded.Snapshot);
        return after;
    }

    [Fact]
    public void Round_trip_keeps_every_contact_and_name()
    {
        ContactTracker before = TrackerWithContacts();

        ContactTracker after = Restart(before);

        Assert.Equal(before.HistoryCounts, after.HistoryCounts);
        Assert.Equal((3, 4), after.HistoryCounts); // jane x2, andrew, angelo
        Assert.Equal(3, after.KnownNameCount);
        Assert.Equal(before.GetContacts("jane"), after.GetContacts("jane"));
        Assert.Equal(before.GetContacts("andrew"), after.GetContacts("andrew"));
    }

    [Fact]
    public void Contacts_are_newest_first_after_reload()
    {
        ContactTracker after = Restart(TrackerWithContacts());

        IReadOnlyList<Contact> contacts = after.GetContacts("jane");

        Assert.Equal(["angelo", "andrew"], contacts.Select(c => c.Person));
        Assert.Equal(new Contact("angelo", 2, 2, T0.AddSeconds(3)), contacts[0]);
    }

    [Fact]
    public void Query_is_answered_for_a_person_after_reload_ignoring_case()
    {
        ContactTracker after = Restart(TrackerWithContacts());

        IReadOnlyList<Contact> contacts = after.GetContacts("ANDREW");

        Contact only = Assert.Single(contacts);
        Assert.Equal(new Contact("jane", 1, 1, T0.AddSeconds(1)), only);
    }

    [Fact]
    public void Alerts_still_reach_contacts_after_reload()
    {
        ContactTracker after = Restart(TrackerWithContacts());

        bool known = after.TryCreateAlerts(
            new InfectionFlag(Guid.NewGuid(), "jane", "test", T0.AddMinutes(5)), T0.AddMinutes(5),
            out _, out IReadOnlyList<ExposureAlert> alerts);

        Assert.True(known);
        Assert.Equal(_angelo, alerts.Single(a => a.Person == "angelo").ClientId);
        Assert.Equal(_andrew, alerts.Single(a => a.Person == "andrew").ClientId);
    }

    [Fact]
    public void Board_state_is_not_restored()
    {
        ContactTracker after = Restart(TrackerWithContacts());

        Assert.False(after.IsGuidOnBoard(_jane));
        Assert.False(after.IsPresent(_jane));
        Assert.False(after.IsPersonIdOnBoard("andrew"));
    }

    [Fact]
    public void Restored_names_are_kept_and_duplicates_still_renamed()
    {
        var before = new ContactTracker();
        Guid otherJane = Guid.NewGuid();
        Move(before, _jane, "jane", 1, 1, 0);
        Move(before, otherJane, "jane", 4, 4, 1); // becomes jane-2

        ContactTracker after = Restart(before);

        // the second jane comes back under the same name. A new client asking for jane takes the
        // name over, because its old holder is not on the board. One more jane, while both are
        // present, is jane-3.
        after.Join(otherJane, "jane", T0.AddMinutes(2), out string returning);
        after.Join(Guid.NewGuid(), "jane", T0.AddMinutes(2), out string rejoined);
        after.Join(Guid.NewGuid(), "jane", T0.AddMinutes(2), out string newcomer);
        Assert.Equal("jane-2", returning);
        Assert.Equal("jane", rejoined);
        Assert.Equal("jane-3", newcomer);
    }

    [Fact]
    public void A_contact_after_reload_is_added_to_the_old_history()
    {
        ContactTracker after = Restart(TrackerWithContacts());
        after.Join(_jane, "jane", T0.AddMinutes(2), out _);
        after.Join(_andrew, "andrew", T0.AddMinutes(2), out _);

        Move(after, _jane, "jane", 0, 0, 200);
        Move(after, _andrew, "andrew", 0, 0, 201);

        Assert.Equal(["andrew", "angelo", "andrew"], after.GetContacts("jane").Select(c => c.Person));
    }

    [Fact]
    public void Missing_file_loads_nothing_without_a_warning()
    {
        HistoryLoadResult loaded = new ContactHistoryStore(HistoryFile).Load();

        Assert.Null(loaded.Snapshot);
        Assert.Null(loaded.Warning);
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{\"version\": 99, \"savedAt\": \"2026-11-26T04:00:00+00:00\", \"people\": [], \"contacts\": {}}")]
    public void Corrupt_file_is_moved_to_bad_and_loads_nothing_with_a_warning(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(HistoryFile, content);
        var store = new ContactHistoryStore(HistoryFile);

        HistoryLoadResult loaded = store.Load();

        Assert.Null(loaded.Snapshot);
        Assert.NotNull(loaded.Warning);
        Assert.Contains(".bad", loaded.Warning);
        Assert.False(File.Exists(HistoryFile));
        Assert.Equal(content, File.ReadAllText(store.BadPath));
    }

    [Fact]
    public void Save_after_a_corrupt_file_writes_a_fresh_one()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(HistoryFile, "garbage");
        var store = new ContactHistoryStore(HistoryFile);
        store.Load();

        store.Save(TrackerWithContacts().ExportHistory(T0));

        Assert.NotNull(new ContactHistoryStore(HistoryFile).Load().Snapshot);
        Assert.Equal("garbage", File.ReadAllText(store.BadPath));
    }

    [Fact]
    public void Save_replaces_the_file_and_leaves_no_temp_file()
    {
        var store = new ContactHistoryStore(HistoryFile); // folder does not exist yet: Save creates it
        store.Save(new ContactTracker().ExportHistory(T0));
        store.Save(TrackerWithContacts().ExportHistory(T0));

        Assert.False(File.Exists(HistoryFile + ".tmp"));
        var reloaded = new ContactTracker();
        reloaded.RestoreHistory(new ContactHistoryStore(HistoryFile).Load().Snapshot!);
        Assert.Equal((3, 4), reloaded.HistoryCounts);
    }

    [Fact]
    public void Save_if_changed_writes_only_after_a_change()
    {
        var store = new ContactHistoryStore(HistoryFile);
        var tracker = new ContactTracker();

        Assert.False(store.SaveIfChanged(tracker, T0)); // nothing yet
        Assert.False(File.Exists(HistoryFile));

        Move(tracker, _jane, "jane", 1, 1, 0); // new name
        Assert.True(store.SaveIfChanged(tracker, T0));
        Assert.False(store.SaveIfChanged(tracker, T0));

        Move(tracker, _jane, "jane", 2, 2, 1); // a move with no contact changes nothing saved
        Assert.False(store.SaveIfChanged(tracker, T0));

        Move(tracker, _andrew, "andrew", 2, 2, 2); // new name and a contact
        Assert.True(store.SaveIfChanged(tracker, T0));
        Assert.Equal((2, 2), Restart(tracker).HistoryCounts);
    }

    [Fact]
    public void Restore_into_a_used_tracker_throws()
    {
        ContactHistorySnapshot snapshot = TrackerWithContacts().ExportHistory(T0);
        ContactTracker used = TrackerWithContacts();

        Assert.Throws<InvalidOperationException>(() => used.RestoreHistory(snapshot));
    }

    [Fact]
    public void File_is_readable_json_with_camel_case_names()
    {
        new ContactHistoryStore(HistoryFile).Save(TrackerWithContacts().ExportHistory(T0));

        string json = File.ReadAllText(HistoryFile);

        Assert.Contains("\"version\": 1", json);
        Assert.Contains("\"people\"", json);
        Assert.Contains("\"metAt\"", json);
        Assert.Contains("\"jane\"", json);
    }
}
