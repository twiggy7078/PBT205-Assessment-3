using System.Text;
using System.Text.Json;
using Pbt205.Messaging;

namespace Pbt205.Tracing.Tests;

/// <summary>FR-04: the flag command's arguments and the InfectionFlag message it publishes.</summary>
public sealed class FlagCommandTests
{
    private static readonly DateTimeOffset FlaggedAt = new(2026, 11, 20, 4, 5, 0, TimeSpan.Zero);

    private static FlagOptions Parse(params string[] args)
    {
        Assert.True(FlagCommand.TryParse(args, "andrew", out FlagOptions? options, out string error), error);
        return options!;
    }

    private static string ParseError(params string[] args)
    {
        Assert.False(FlagCommand.TryParse(args, "andrew", out FlagOptions? options, out string error));
        Assert.Null(options);
        Assert.NotEmpty(error);
        return error;
    }

    [Fact]
    public void Endpoint_and_person_are_read_in_query_order()
    {
        FlagOptions options = Parse("100.74.122.113:5672", "Jane-2");

        Assert.Equal("100.74.122.113:5672", options.EndpointText);
        Assert.Equal("Jane-2", options.Person);
    }

    [Fact]
    public void Person_is_trimmed()
    {
        Assert.Equal("jane", Parse("5672", "  jane ").Person);
    }

    [Fact]
    public void Flagged_by_defaults_to_the_login_name()
    {
        Assert.Equal("andrew", Parse("5672", "jane").FlaggedBy);
    }

    [Theory]
    [InlineData("--by", "angelo", "5672", "jane")]
    [InlineData("5672", "--by", "angelo", "jane")]
    [InlineData("5672", "jane", "--by", "angelo")]
    public void By_option_can_go_anywhere(params string[] args)
    {
        FlagOptions options = Parse(args);

        Assert.Equal("5672", options.EndpointText);
        Assert.Equal("jane", options.Person);
        Assert.Equal("angelo", options.FlaggedBy);
    }

    [Fact]
    public void By_option_can_be_empty()
    {
        Assert.Equal(string.Empty, Parse("5672", "jane", "--by", "").FlaggedBy);
    }

    [Theory]
    [InlineData]
    [InlineData("5672")]
    [InlineData("5672", "jane", "andrew")]
    public void Wrong_number_of_arguments_is_an_error(params string[] args)
    {
        ParseError(args);
    }

    [Fact]
    public void Blank_person_is_an_error()
    {
        Assert.Contains("empty", ParseError("5672", "   "));
    }

    [Fact]
    public void By_without_a_value_is_an_error()
    {
        Assert.Contains("--by", ParseError("5672", "jane", "--by"));
    }

    [Fact]
    public void Unknown_option_is_an_error()
    {
        Assert.Contains("--loud", ParseError("5672", "jane", "--loud"));
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    [InlineData("/?")]
    public void Help_is_recognised(string arg)
    {
        Assert.True(FlagCommand.IsHelpRequest(["5672", arg]));
    }

    [Fact]
    public void Normal_arguments_are_not_a_help_request()
    {
        Assert.False(FlagCommand.IsHelpRequest(["5672", "jane"]));
    }

    [Fact]
    public void Flag_carries_the_id_person_flagger_and_utc_time()
    {
        Guid id = Guid.NewGuid();
        var local = new DateTimeOffset(2026, 11, 20, 15, 5, 0, TimeSpan.FromHours(11));

        InfectionFlag flag = FlagCommand.CreateFlag(new FlagOptions("5672", "Jane-2", "andrew"), id, local);

        Assert.Equal(id, flag.FlagId);
        Assert.Equal("Jane-2", flag.Person);
        Assert.Equal("andrew", flag.FlaggedBy);
        Assert.Equal(FlaggedAt, flag.FlaggedAt);
        Assert.Equal(TimeSpan.Zero, flag.FlaggedAt.Offset);
    }

    [Fact]
    public void Routing_key_is_the_flagged_person()
    {
        InfectionFlag flag = FlagCommand.CreateFlag(new FlagOptions("5672", "Jane-2", "andrew"), Guid.NewGuid(), FlaggedAt);

        Assert.Equal("Jane-2", FlagCommand.RoutingKeyFor(flag));
    }

    [Fact]
    public void Json_matches_contracts_v2()
    {
        var id = Guid.Parse("c41a0000-0000-0000-0000-000000000001");
        InfectionFlag flag = FlagCommand.CreateFlag(new FlagOptions("5672", "jane", "andrew"), id, FlaggedAt);

        using JsonDocument json = JsonDocument.Parse(Encoding.UTF8.GetString(JsonMessageSerializer.Serialize(flag)));
        JsonElement root = json.RootElement;

        Assert.Equal(id, root.GetProperty("flagId").GetGuid());
        Assert.Equal("jane", root.GetProperty("person").GetString());
        Assert.Equal("andrew", root.GetProperty("flaggedBy").GetString());
        Assert.Equal(FlaggedAt, root.GetProperty("flaggedAt").GetDateTimeOffset());
    }

    [Fact]
    public void Flag_from_the_command_alerts_the_contacts_of_that_person()
    {
        // End to end without a broker: the flag the command builds is the one the tracker acts on.
        var tracker = new ContactTracker();
        Guid jane = Guid.NewGuid();
        Guid andrew = Guid.NewGuid();
        tracker.TryUpdatePosition(jane, "Jane", 2, 2, FlaggedAt.AddMinutes(-2), out _, out _);
        tracker.TryUpdatePosition(andrew, "andrew", 2, 2, FlaggedAt.AddMinutes(-1), out _, out _);

        InfectionFlag flag = FlagCommand.CreateFlag(Parse("5672", "jane"), Guid.NewGuid(), FlaggedAt);
        bool known = tracker.TryCreateAlerts(flag, FlaggedAt, out string infected, out IReadOnlyList<ExposureAlert> alerts);

        Assert.True(known);
        Assert.Equal("Jane", infected);
        ExposureAlert alert = Assert.Single(alerts);
        Assert.Equal("andrew", alert.Person);
        Assert.Equal(flag.FlagId, alert.FlagId);
    }
}
