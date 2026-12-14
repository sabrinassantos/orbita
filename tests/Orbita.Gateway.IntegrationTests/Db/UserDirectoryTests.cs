using Npgsql;
using Orbita.Gateway.Data.Persistence;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Db;

public class UserDirectoryTests
{
    private static UserDirectory Create() =>
        new(new TenantScopedDbContextFactory(NpgsqlDataSource.Create(TestDb.AppConnectionString), []));

    [Fact]
    public async Task Existing_user_resolves_with_team_cap_plan_and_aliases()
    {
        var user = await Create().FindAsync("vertice", SeedTests.AnaSub);

        Assert.NotNull(user);
        Assert.Equal("Ana", user.DisplayName);
        Assert.Equal("Engenharia", user.Team.Name);
        Assert.True(user.Team.MonthlyCapUsd > 0);
        Assert.Equal("basico", user.Plan.Code);
        Assert.Equal(["orbita-economico"], user.Plan.AllowedAliases);
    }

    [Fact]
    public async Task User_of_another_tenant_is_absent_like_a_nonexistent_sub()
    {
        var directory = Create();

        var otherTenant = await directory.FindAsync("vertice", SeedTests.BrunoSub);
        var nonexistent = await directory.FindAsync("vertice", "00000000-0000-4000-8000-00000000dead");

        Assert.Null(otherTenant);
        Assert.Null(nonexistent);
    }

    [Fact]
    public async Task Unknown_tenant_resolves_nobody()
    {
        Assert.Null(await Create().FindAsync("inexistente", SeedTests.AnaSub));
    }
}
