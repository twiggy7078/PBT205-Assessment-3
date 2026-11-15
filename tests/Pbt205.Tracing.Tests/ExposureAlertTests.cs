using System.Text;
using System.Text.Json;
using Pbt205.Messaging;

namespace Pbt205.Tracing.Tests;

/// <summary>FR-05: the tracker alerts each distinct contact of a flagged person, once per flag.</summary>
public sealed class ExposureAlertTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 4, 0, 0, TimeSpan.Zero);

    private readonly ContactTracker _tracker = new();
    private readonly Guid _jane = Guid.NewGuid();
    private readonly Guid _andrew = Guid.NewGuid();
    private readonly Guid _angelo = Guid.NewGuid();
    private readonly Guid _jacobo = Guid.NewGuid();

    private void Move(Guid client, string person, int x, int y, int seconds) =>
        _tracker.TryUpdatePosition(client, person, x, y, T0.AddSeconds(seconds), out _, out _);

    private static InfectionFlag Flag(string person) => new(Guid.NewGuid(), person, "test", T0.AddMinutes(5));

    [Fact]
    public void Unknown_person_returns_false_and_no_alerts()
    {
        Move(_jane, "jane", 1, 1, 0);

        bool known = _tracker.TryCreateAlerts(Flag("nobody"), T0, out _, out IReadOnlyList<ExposureAlert> alerts);

        Assert.False(known);
        Assert.Empty(alerts);
    }

    [Fact]
    public void Known_person_with_no_contacts_returns_true_and_no_alerts()
    {
        Move(_jane, "jane", 1, 1, 0);
        Move(_andrew, "andrew", 5, 5, 1);

        bool known = _tracker.TryCreateAlerts(Flag("jane"), T0, out string infected, out IReadOnlyList<ExposureAlert> alerts);

        Assert.True(known);
        Assert.Equal("jane", infected);
        Assert.Empty(alerts);
    }

    [Fact]
    public void Each_contact_gets_one_alert_routed_to_their_own_client_id()
    {
        Move(_jane, "jane", 3, 3, 0);
        Move(_andrew, "andrew", 3, 3, 1);
        Move(_angelo, "angelo", 3, 3, 2);
        Move(_jacobo, "jacobo", 8, 8, 3); // never meets jane

        _tracker.TryCreateAlerts(Flag("jane"), T0, out _, out IReadOnlyList<ExposureAlert> alerts);

        Assert.Equal(2, alerts.Count);
        Assert.Equal(_andrew, alerts.Single(a => a.Person == "andrew").ClientId);
        Assert.Equal(_angelo, alerts.Single(a => a.Person == "angelo").ClientId);
        Assert.DoesNotContain(alerts, a => a.ClientId == _jacobo || a.ClientId == _jane);
    }

    [Fact]
    public void Repeated_contacts_give_one_alert_with_count_and_latest_contact()
    {
        Move(_jane, "jane", 3, 3, 0);
        Move(_andrew, "andrew", 3, 3, 1);   // contact 1 at (3, 3)
        Move(_andrew, "andrew", 4, 4, 2);
        Move(_jane, "jane", 4, 4, 3);       // contact 2 at (4, 4)
        Move(_andrew, "andrew", 0, 0, 4);
        Move(_andrew, "andrew", 4, 4, 9);   // contact 3 at (4, 4), the latest

        _tracker.TryCreateAlerts(Flag("jane"), T0, out _, out IReadOnlyList<ExposureAlert> alerts);

        ExposureAlert alert = Assert.Single(alerts);
        Assert.Equal(3, alert.ContactCount);
        Assert.Equal(T0.AddSeconds(9), alert.LastContactAt);
        Assert.Equal((4, 4), (alert.X, alert.Y));
    }

    [Fact]
    public void Alert_carries_the_flag_id_and_infected_person()
    {
        Move(_jane, "jane", 3, 3, 0);
        Move(_andrew, "andrew", 3, 3, 1);
        InfectionFlag flag = Flag("jane");
        DateTimeOffset now = T0.AddMinutes(6);

        _tracker.TryCreateAlerts(flag, now, out _, out IReadOnlyList<ExposureAlert> alerts);

        ExposureAlert alert = Assert.Single(alerts);
        Assert.Equal(flag.FlagId, alert.FlagId);
        Assert.Equal("jane", alert.InfectedPerson);
        Assert.Equal(now, alert.AlertedAt);
        Assert.NotEqual(Guid.Empty, alert.AlertId);
    }

    [Fact]
    public void Flag_name_is_matched_ignoring_case_and_resolved_to_tracker_name()
    {
        Move(_jane, "Jane", 3, 3, 0);
        Move(_andrew, "andrew", 3, 3, 1);

        bool known = _tracker.TryCreateAlerts(Flag("  JANE "), T0, out string infected, out IReadOnlyList<ExposureAlert> alerts);

        Assert.True(known);
        Assert.Equal("Jane", infected);
        Assert.Equal("Jane", Assert.Single(alerts).InfectedPerson);
    }

    [Fact]
    public void Duplicate_names_alert_the_renamed_person_by_their_own_client_id()
    {
        Guid jane2 = Guid.NewGuid();
        Move(_jane, "jane", 0, 0, 0);
        Move(jane2, "jane", 3, 3, 1);       // tracker renames to jane-2
        Move(_andrew, "andrew", 3, 3, 2);

        _tracker.TryCreateAlerts(Flag("andrew"), T0, out _, out IReadOnlyList<ExposureAlert> alerts);

        ExposureAlert alert = Assert.Single(alerts);
        Assert.Equal("jane-2", alert.Person);
        Assert.Equal(jane2, alert.ClientId);
    }

    [Fact]
    public void Alerts_are_not_transitive()
    {
        // jane meets andrew, andrew later meets angelo. Flagging jane alerts andrew only.
        Move(_jane, "jane", 3, 3, 0);
        Move(_andrew, "andrew", 3, 3, 1);
        Move(_andrew, "andrew", 6, 6, 2);
        Move(_angelo, "angelo", 6, 6, 3);

        _tracker.TryCreateAlerts(Flag("jane"), T0, out _, out IReadOnlyList<ExposureAlert> alerts);

        Assert.Equal("andrew", Assert.Single(alerts).Person);
    }

    [Fact]
    public void Flagging_again_includes_contacts_made_since_the_first_flag()
    {
        Move(_jane, "jane", 3, 3, 0);
        Move(_andrew, "andrew", 3, 3, 1);
        _tracker.TryCreateAlerts(Flag("jane"), T0, out _, out IReadOnlyList<ExposureAlert> first);

        Move(_angelo, "angelo", 3, 3, 10);
        _tracker.TryCreateAlerts(Flag("jane"), T0, out _, out IReadOnlyList<ExposureAlert> second);

        Assert.Single(first);
        Assert.Equal(["andrew", "angelo"], second.Select(a => a.Person).Order());
        Assert.NotEqual(first[0].FlagId, second[0].FlagId);
    }

    [Fact]
    public void Alerts_are_ordered_most_recent_contact_first()
    {
        Move(_jane, "jane", 3, 3, 0);
        Move(_andrew, "andrew", 3, 3, 1);
        Move(_angelo, "angelo", 3, 3, 5);

        _tracker.TryCreateAlerts(Flag("jane"), T0, out _, out IReadOnlyList<ExposureAlert> alerts);

        Assert.Equal(["angelo", "andrew"], alerts.Select(a => a.Person));
    }

    [Fact]
    public void Build_skips_contacts_without_a_known_client_id_and_the_infected_person()
    {
        Guid andrew = Guid.NewGuid();
        Contact[] history =
        [
            new("andrew", 1, 1, T0),
            new("ghost", 2, 2, T0),
            new("JANE", 3, 3, T0), // the infected person never alerts themselves
        ];

        IReadOnlyList<ExposureAlert> alerts = ExposureAlerts.Build(
            Flag("jane"), "jane", history,
            name => name == "andrew" ? andrew : null,
            T0);

        Assert.Equal(andrew, Assert.Single(alerts).ClientId);
    }

    [Fact]
    public void Routing_key_is_lowercase_guid_with_hyphens()
    {
        var id = Guid.Parse("9F20C1D2-1111-2222-3333-444455556666");

        Assert.Equal("9f20c1d2-1111-2222-3333-444455556666", AlertRouting.KeyFor(id));
    }

    [Fact]
    public void Alert_json_matches_the_contract_field_names()
    {
        var alert = new ExposureAlert(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "andrew", "jane",
            T0, 3, 7, 2, T0.AddMinutes(5));

        byte[] body = JsonMessageSerializer.Serialize(alert);
        using JsonDocument json = JsonDocument.Parse(body);
        string[] names = json.RootElement.EnumerateObject().Select(p => p.Name).ToArray();

        Assert.Equal(
            ["alertId", "flagId", "clientId", "person", "infectedPerson", "lastContactAt", "x", "y", "contactCount", "alertedAt"],
            names);
        Assert.Equal(alert, JsonMessageSerializer.Deserialize<ExposureAlert>(body));
    }

    [Fact]
    public void Infection_flag_reads_from_contract_json()
    {
        const string text = """
            { "flagId": "c41a0000-0000-0000-0000-000000000001", "person": "jane",
              "flaggedBy": "andrew", "flaggedAt": "2026-11-20T04:05:00+00:00" }
            """;

        InfectionFlag flag = JsonMessageSerializer.Deserialize<InfectionFlag>(Encoding.UTF8.GetBytes(text));

        Assert.Equal("jane", flag.Person);
        Assert.Equal("andrew", flag.FlaggedBy);
        Assert.Equal(T0.AddMinutes(5), flag.FlaggedAt);
    }
}
