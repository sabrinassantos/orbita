using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>
/// Teste genérico de isolamento (AGENTS.md): percorre os endpoints autenticados com dois Tenants semeados e confere
/// que o usuário de um nunca recebe dado do outro. Endpoint novo que lê dado de Tenant entra na lista abaixo.
/// </summary>
public class IsolationTests
{
    private sealed record Endpoint(string Name, Func<HttpClient, Task<ApiResult>> Call);

    private static readonly Endpoint[] Endpoints =
    [
        new("GET /v1/models", c => c.GetModels()),
        new("GET /v1/usage", c => c.GetUsage()),
        new("POST /v1/messages", c => c.PostMessages(ApiHelpers.Message(text: "pergunta qualquer"))),
    ];

    // Tudo o que identifica um Tenant: seu id, nomes de equipe e de usuário, ids de equipe e de Plano e o sub.
    private static readonly string[] AnaModels = ["orbita-auto", "orbita-economico"];
    private static readonly string[] BrunoModels = ["orbita-auto", "orbita-economico", "orbita-premium"];
    private static readonly string[] VerticeMarkers =
        ["vertice", "Vértice", "Engenharia", "Ana", TestIssuer.AnaSub, "11111111-0000-4000-8000"];
    private static readonly string[] AcmeMarkers =
        ["acme", "Acme", "Operações", "Bruno", TestIssuer.BrunoSub, "22222222-0000-4000-8000"];

    public static TheoryData<string> Cases() => new(Endpoints.Select(e => e.Name));

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task User_never_receives_data_of_the_other_tenant(string endpointName)
    {
        var endpoint = Endpoints.Single(e => e.Name == endpointName);
        using var factory = new GatewayFactory();

        var ana = await endpoint.Call(factory.ClientWith(factory.Issuer.Ana()));
        var bruno = await endpoint.Call(factory.ClientWith(factory.Issuer.Bruno()));

        Assert.Equal(200, ana.Status);
        Assert.Equal(200, bruno.Status);
        foreach (var marker in AcmeMarkers) Assert.DoesNotContain(marker, ana.Raw, StringComparison.OrdinalIgnoreCase);
        foreach (var marker in VerticeMarkers) Assert.DoesNotContain(marker, bruno.Raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Each_request_context_uses_only_the_tenant_team_and_plan_of_its_own_token()
    {
        using var factory = new GatewayFactory();

        await factory.ClientWith(factory.Issuer.Ana()).PostMessages(ApiHelpers.Message());
        await factory.ClientWith(factory.Issuer.Bruno()).PostMessages(ApiHelpers.Message());
        // Bruno (acme) com o tenant de vertice no token: não existe lá, então nada de equipe ou Plano de ninguém.
        await factory.ClientWith(factory.Issuer.Token(TestIssuer.BrunoSub, "vertice")).PostMessages(ApiHelpers.Message());

        var lines = factory.Logs.Lines.Where(l => l.Contains("request_id=req_")).ToList();
        Assert.Contains(lines, l => l.Contains("tenant_id=vertice") && l.Contains($"user_id={TestIssuer.AnaSub}") && l.Contains("team_id=11111111-0000-4000-8000-0000000000a1"));
        Assert.Contains(lines, l => l.Contains("tenant_id=acme") && l.Contains($"user_id={TestIssuer.BrunoSub}") && l.Contains("team_id=22222222-0000-4000-8000-0000000000a1"));
        var crossed = lines.Single(l => l.Contains("tenant_id=vertice") && l.Contains(TestIssuer.BrunoSub));
        Assert.DoesNotContain("22222222", crossed);
        Assert.Contains("code=user_not_provisioned", crossed);
    }

    [Fact]
    public async Task Concurrent_requests_of_both_tenants_never_mix_tenants_on_pooled_connections()
    {
        using var factory = new GatewayFactory();
        var ana = factory.ClientWith(factory.Issuer.Ana());
        var bruno = factory.ClientWith(factory.Issuer.Bruno());

        var calls = Enumerable.Range(0, 40).Select(async i =>
        {
            var (client, expected) = i % 2 == 0 ? (ana, AnaModels) : (bruno, BrunoModels);
            var r = await client.GetModels();
            Assert.Equal(expected, r.ModelIds());
        });
        await Task.WhenAll(calls);
    }
}
