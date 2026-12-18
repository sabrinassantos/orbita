using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>
/// Independência de provedor (ADR-001, garantia 2): as mesmas decisões de orçamento, PII e auditoria com o catálogo
/// apontando para <c>anthropic</c> ou para <c>openai</c>. Rota e aliases ficam em <c>MessagesTests</c> e <c>RoutingTests</c>.
/// Os dois nomes usam o adaptador Simulated: o teste prova que o núcleo não decide pelo nome do provedor, não que dois
/// adaptadores reais se comportam igual (só existe o da Anthropic; o contrato dele está em <c>AnthropicProviderTests</c>).
/// </summary>
public class ProviderAgnosticismTests
{
    public static TheoryData<CatalogKind, string> Catalogs => new()
    {
        { CatalogKind.SimulatedAsAnthropic, "anthropic" },
        { CatalogKind.SimulatedAsOpenAi, "openai" },
    };

    private static GatewayFactory Factory(CatalogKind kind) =>
        new(catalog: kind, extraConfig: BudgetConfig.OneUsdPerOutputToken(), timeProvider: new FakeTimeProvider(BudgetConfig.Now));

    [Theory]
    [MemberData(nameof(Catalogs))]
    public async Task Budget_settles_the_same_cost_and_blocks_the_same_way(CatalogKind kind, string provider)
    {
        _ = provider;
        await using var t = await TempTenant.CreateAsync(teamCap: 5, quota: 100);
        using var f = Factory(kind);
        var client = f.ClientWith(t.Token(f));

        var ok = await client.PostMessages(ApiHelpers.Message(text: "mesmo texto", maxTokens: 3));
        var spent = ok.Body.GetProperty("usage").GetProperty("output_tokens").GetDecimal();
        var usage = await client.GetUsage();
        var callsBefore = f.Simulated.Calls;
        var blocked = await client.PostMessages(ApiHelpers.Message(text: "mesmo texto", maxTokens: 100));

        Assert.Equal(200, ok.Status);
        Assert.True(spent > 0);
        Assert.Equal(spent, usage.Body.GetProperty("team_cap").GetProperty("spent_usd").GetDecimal());
        Assert.Equal(0, await t.CountAsync("state = 'open'"));
        Assert.Equal(429, blocked.Status);
        Assert.Equal("budget_exceeded", blocked.ErrorCode);
        Assert.Equal("team_cap", blocked.Body.GetProperty("error").GetProperty("limit").GetString());
        Assert.Equal(callsBefore, f.Simulated.Calls);
    }

    [Theory]
    [MemberData(nameof(Catalogs))]
    public async Task Pii_is_masked_before_the_provider_and_restored_after(CatalogKind kind, string provider)
    {
        _ = provider;
        await using var t = await TempTenant.CreateAsync(teamCap: 1000, quota: 1000);
        using var f = Factory(kind);
        var cpf = AuditSamples.Cpf(61);

        var r = await f.ClientWith(t.Token(f)).PostMessages(ApiHelpers.Message(text: $"CPF {cpf} e e-mail ana@example.com"));

        Assert.Equal(200, r.Status);
        Assert.Equal(["CPF [CPF_1] e e-mail [EMAIL_1]"], f.Simulated.LastTexts);
        var text = r.Body.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.Contains(cpf, text);
        Assert.Contains("ana@example.com", text);
    }

    [Theory]
    [MemberData(nameof(Catalogs))]
    public async Task Audit_records_the_provider_and_never_the_content(CatalogKind kind, string provider)
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 1000, quota: 1000);
        using var f = Factory(kind);
        var cpf = AuditSamples.Cpf(62);

        var r = await f.ClientWith(t.Token(f)).PostMessages(ApiHelpers.Message(text: $"CPF {cpf} frase-unica-de-auditoria-7c1e"));

        var json = await AuditSamples.RowJsonAsync(t.Id, r.Header("x-orbita-request-id") ?? r.RequestId!);
        Assert.NotNull(json);
        var row = JsonDocument.Parse(json).RootElement;
        Assert.Equal("ok", row.GetProperty("status").GetString());
        Assert.Equal(provider, row.GetProperty("provider").GetString());
        Assert.Equal("orbita-economico", row.GetProperty("alias").GetString());
        Assert.Equal(r.Body.GetProperty("usage").GetProperty("output_tokens").GetInt32(), row.GetProperty("tokens_out").GetInt32());
        Assert.DoesNotContain(cpf, json);
        Assert.DoesNotContain("frase-unica-de-auditoria-7c1e", json);
    }
}
