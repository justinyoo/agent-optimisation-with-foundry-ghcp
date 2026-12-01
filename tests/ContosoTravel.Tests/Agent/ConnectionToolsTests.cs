using ContosoTravel.Agent.Tools;
using Xunit;
using static ContosoTravel.Tests.Agent.AgentFixtures;

namespace ContosoTravel.Tests.Agent;

public sealed class ConnectionToolsTests
{
    private readonly ConnectionTools _connections = new(Store);

    [Fact]
    public void Checks_next_day_connection_from_explicit_dates()
    {
        var result = _connections.CheckConnection("FL-001", "FL-004", "2027-10-11", "2027-10-12");

        Assert.Equal("allowed", result["status"]!.GetValue<string>());
        Assert.False(result["hard_gate_blocked"]!.GetValue<bool>());
        Assert.Equal("CT-09", result["checked_rule_id"]!.GetValue<string>());
        Assert.Equal(200L, result["connection_minutes"]!.GetValue<long>());
        Assert.Equal(60, result["minimum_minutes"]!.GetValue<int>());
        Assert.Equal("2027-10-12", result["arrival_date"]!.GetValue<string>());
    }

    [Fact]
    public void Blocks_short_and_impossible_connections()
    {
        var shortConnection = _connections.CheckConnection("FL-018", "FL-019", "2027-10-11", "2027-10-11");
        var wrongDay = _connections.CheckConnection("FL-001", "FL-004", "2027-10-11", "2027-10-11");

        Assert.True(shortConnection["hard_gate_blocked"]!.GetValue<bool>());
        Assert.Equal(35L, shortConnection["connection_minutes"]!.GetValue<long>());
        Assert.Contains("CT-09", CitedRuleIds(shortConnection));
        Assert.True(wrongDay["hard_gate_blocked"]!.GetValue<bool>());
        Assert.True(wrongDay["connection_minutes"]!.GetValue<long>() < 0);
    }

    [Theory]
    [InlineData("US", "09:20", false, 45)]
    [InlineData("US", "09:19", true, 45)]
    [InlineData("CA", "09:35", false, 60)]
    [InlineData("CA", "09:34", true, 60)]
    [InlineData("", "09:35", true, 0)]
    public void Connection_thresholds_and_missing_country_are_checked(string destinationCountry, string departure, bool blocked, int minimum)
    {
        var root = Directory.CreateTempSubdirectory("contoso-connection-");
        try
        {
            var catalogs = Directory.CreateDirectory(Path.Combine(root.FullName, "catalogs")).FullName;
            File.WriteAllText(Path.Combine(catalogs, "airports.json"),
                $$"""[{"iata":"AAA","country":"US"},{"iata":"BBB","country":"US"},{"iata":"CCC","country":"{{destinationCountry}}"}]""");
            File.WriteAllText(Path.Combine(catalogs, "cities.json"), "[]");
            File.WriteAllText(Path.Combine(catalogs, "flights.json"),
                $$"""{"flights":[{"id":"F1","origin":"AAA","dest":"BBB","arrival":"08:35"},{"id":"F2","origin":"BBB","dest":"CCC","departure":"{{departure}}"}]}""");
            var result = new ConnectionTools(new FixtureStore(root.FullName))
                .CheckConnection("F1", "F2", "2027-10-11", "2027-10-11");

            Assert.Equal(blocked, result["hard_gate_blocked"]!.GetValue<bool>());
            if (minimum == 0)
                Assert.Equal("invalid", result["status"]!.GetValue<string>());
            else
                Assert.Equal(minimum, result["minimum_minutes"]!.GetValue<int>());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("FL-001", "FL-004", "", "2027-10-12")]
    [InlineData("FL-001", "FL-004", "2027-10-11", "12/10/2027")]
    [InlineData("FL-001", "FL-005", "2027-10-11", "2027-10-12")]
    [InlineData("FL-001", "FL-999", "2027-10-11", "2027-10-12")]
    [InlineData("FL-024", "FL-025", "2027-10-11", "2027-10-12")]
    [InlineData("FL-001", "FL-004", "9999-12-31", "9999-12-31")]
    public void Missing_or_unusable_evidence_is_not_reported_as_allowed(
        string first, string second, string firstDate, string secondDate)
    {
        var result = _connections.CheckConnection(first, second, firstDate, secondDate);

        Assert.Equal("invalid", result["status"]!.GetValue<string>());
        Assert.True(result["hard_gate_blocked"]!.GetValue<bool>());
        Assert.NotEmpty(result["errors"]!.AsArray());
    }
}
