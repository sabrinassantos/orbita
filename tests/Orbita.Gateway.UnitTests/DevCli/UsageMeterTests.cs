using Orbita.Dev.Cli;

namespace Orbita.Gateway.UnitTests.DevCli;

public class UsageMeterTests
{
    private static string Json(int quotaPercent, int teamPercent) => $$$"""
        {"period":{"start":"2026-12-01T00:00:00Z","end":"2027-01-01T00:00:00Z"},
         "quota":{"spent_usd":1.5,"reserved_usd":0.25,"limit_usd":5.0,"percent":{{{quotaPercent}}}},
         "team_cap":{"spent_usd":2,"reserved_usd":0,"limit_usd":50,"percent":{{{teamPercent}}}}}
        """;

    [Fact]
    public void The_meter_shows_period_spent_reserved_limit_and_the_percent_given_by_the_gateway()
    {
        var text = UsageMeter.Format(Json(35, 4));

        Assert.Contains("2026-12-01 a 2027-01-01", text);
        Assert.Contains("gasto US$ 1.5000 | reservado US$ 0.2500 | limite US$ 5.00 | 35%", text);
        Assert.Contains("Teto da equipe", text);
        Assert.Contains("| 4%", text);
        Assert.DoesNotContain("ATENÇÃO", text);
    }

    [Theory]
    [InlineData(79, 0, false)]
    [InlineData(80, 0, true)]
    [InlineData(0, 85, true)]
    public void The_warning_starts_at_80_percent(int quota, int team, bool warns) =>
        Assert.Equal(warns, UsageMeter.Format(Json(quota, team)).Contains("ATENÇÃO"));

    [Fact]
    public void Only_the_line_that_reached_the_limit_carries_the_warning()
    {
        var lines = UsageMeter.Format(Json(85, 4)).Split('\n');

        Assert.Contains("ATENÇÃO", lines.Single(l => l.Contains("Cota")));
        Assert.DoesNotContain("ATENÇÃO", lines.Single(l => l.Contains("Teto")));
    }
}
