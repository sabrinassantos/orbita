using Anthropic.Models.Models;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class SdkModelsTests
{
    private static readonly string[] BasicAliases = ["orbita-auto", "orbita-economico"];
    private static readonly string[] PremiumAliases = ["orbita-auto", "orbita-economico", "orbita-premium"];

    private static async Task<string[]> AllowedAliases(GatewayFactory f, string token)
    {
        var page = await f.WithApiKey(token).Models.List();
        return page.Items.Select(m => m.ID).ToArray();
    }

    [Fact]
    public async Task Basic_plan_lists_only_its_aliases_plus_auto()
    {
        using var f = new GatewayFactory();
        var ids = await AllowedAliases(f, f.Issuer.Ana(SdkClients.SdkClientId));
        Assert.Equal(BasicAliases, ids.OrderBy(x => x));
    }

    [Fact]
    public async Task Premium_plan_also_lists_the_premium_alias()
    {
        using var f = new GatewayFactory();
        var ids = await AllowedAliases(f, f.Issuer.Bruno(SdkClients.SdkClientId));
        Assert.Equal(PremiumAliases, ids.OrderBy(x => x));
    }

    [Fact]
    public async Task Every_item_has_the_fields_the_sdk_models()
    {
        using var f = new GatewayFactory();
        var page = await f.AsBruno().Models.List();

        Assert.NotEmpty(page.Items);
        foreach (var m in page.Items)
        {
            Assert.False(string.IsNullOrWhiteSpace(m.ID));
            Assert.False(string.IsNullOrWhiteSpace(m.DisplayName), $"display_name vazio em {m.ID}");
            Assert.NotEqual(default, m.CreatedAt);
            Assert.Equal("model", m.Type.ToString());
        }
    }

    [Fact]
    public async Task The_list_comes_from_the_plan_in_the_database_not_from_the_token()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 100, quota: 100); // Plano premium
        using var f = new GatewayFactory();
        var token = t.Token(f);
        var brunoBefore = await AllowedAliases(f, f.Issuer.Bruno(SdkClients.SdkClientId));

        var before = await AllowedAliases(f, token);
        await TempTenant.Exec(t.Id, $"UPDATE plans SET allowed_aliases = ARRAY['orbita-economico'] WHERE id = '{t.PremiumPlan}'");
        var after = await AllowedAliases(f, token); // o mesmo token, o Plano mudou

        Assert.Contains("orbita-premium", before);
        Assert.DoesNotContain("orbita-premium", after);
        Assert.Equal(brunoBefore.OrderBy(x => x), (await AllowedAliases(f, f.Issuer.Bruno(SdkClients.SdkClientId))).OrderBy(x => x)); // outro Tenant não muda
    }

    [Fact]
    public async Task Each_tenant_sees_only_its_own_exclusive_alias_in_both_directions()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 100, quota: 100);
        await TempTenant.Exec(t.Id, $"UPDATE plans SET allowed_aliases = ARRAY['orbita-premium'] WHERE id = '{t.PremiumPlan}'"); // só o premium
        using var f = new GatewayFactory();

        var temp = await AllowedAliases(f, t.Token(f));
        var ana = await AllowedAliases(f, f.Issuer.Ana(SdkClients.SdkClientId)); // só o econômico

        Assert.Contains("orbita-premium", temp);
        Assert.DoesNotContain("orbita-economico", temp);
        Assert.Contains("orbita-economico", ana);
        Assert.DoesNotContain("orbita-premium", ana);
    }
}
