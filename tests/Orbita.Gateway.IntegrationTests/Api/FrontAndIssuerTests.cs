using System.Security.Claims;
using Orbita.Gateway.Api.Auth;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class FrontAndIssuerTests
{
    private static ClaimsPrincipal Principal(string? azp) =>
        new(new ClaimsIdentity(new[]
        {
            new Claim("sub", "s-1"), new Claim("tenant_id", "vertice"),
        }.Concat(azp is null ? [] : [new Claim("azp", azp)]), "test"));

    [Theory]
    [InlineData("orbita-office", "Office")]
    [InlineData("orbita-dev", "Dev")]
    [InlineData("claude-code", null)]
    [InlineData(null, null)]
    public void Azp_maps_to_front_and_unknown_azp_gives_null_front(string? azp, string? expected)
    {
        var caller = CallerAccessor.FromClaims(Principal(azp), new AuthOptions());
        Assert.NotNull(caller);
        Assert.Equal(expected, caller.Frente);
    }

    [Fact]
    public void Tenant_claim_name_is_configurable()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "s"), new Claim("org", "acme")], "test"));
        Assert.Null(CallerAccessor.FromClaims(principal, new AuthOptions()));
        Assert.Equal("acme", CallerAccessor.FromClaims(principal, new AuthOptions { TenantClaim = "org" })!.TenantId);
    }

    [Theory]
    [InlineData("orbita-office")]
    [InlineData("orbita-dev")]
    [InlineData("claude-code")]
    public async Task Request_is_accepted_for_known_and_unknown_azp_and_front_reaches_the_log(string azp)
    {
        using var factory = new GatewayFactory();
        var result = await factory.ClientWith(factory.Issuer.Ana(azp)).PostMessages(ApiHelpers.Message());

        Assert.Equal(200, result.Status);
        var expected = azp switch { "orbita-office" => "Office", "orbita-dev" => "Dev", _ => "sem_frente" };
        Assert.Contains(factory.Logs.Lines, l => l.Contains($"frente={expected}") && l.Contains("code=ok"));
    }

    public static IEnumerable<object[]> Issuers() =>
    [
        [TestIssuer.Orbita()],
        [TestIssuer.Keycloak()],
    ];

    /// <summary>A mesma suíte, com dois emissores de iss/aud/chave diferentes, sem mudar código: só configuração.</summary>
    [Theory]
    [MemberData(nameof(Issuers))]
    public async Task Same_suite_passes_with_either_issuer(TestIssuer issuer)
    {
        using var factory = new GatewayFactory(issuer);

        Assert.Equal(["orbita-auto", "orbita-economico"], (await factory.ClientWith(issuer.Ana()).GetModels()).ModelIds());
        Assert.Equal(["orbita-auto", "orbita-economico", "orbita-premium"], (await factory.ClientWith(issuer.Bruno()).GetModels()).ModelIds());
        Assert.Equal(200, (await factory.ClientWith(issuer.Ana()).PostMessages(ApiHelpers.Message())).Status);
        Assert.Equal(403, (await factory.ClientWith(issuer.Ana()).PostMessages(ApiHelpers.Message("orbita-premium"))).Status);
        Assert.Equal(401, (await factory.CreateClient().GetModels()).Status);

        // Token do outro emissor não vale.
        var foreign = issuer.Issuer == TestIssuer.Orbita().Issuer ? TestIssuer.Keycloak() : TestIssuer.Orbita();
        Assert.Equal(401, (await factory.ClientWith(foreign.Ana()).GetModels()).Status);
    }
}
