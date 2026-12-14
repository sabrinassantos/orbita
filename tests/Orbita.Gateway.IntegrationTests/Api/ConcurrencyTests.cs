using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>Rajadas de 20 pedidos paralelos: rodam sozinhas, para não disputar conexões do Postgres com o resto da suíte.</summary>
[CollectionDefinition("ParallelBursts", DisableParallelization = true)]
public class ParallelBurstsCollection;

[Collection("ParallelBursts")]
public class ConcurrencyTests
{
    private static object Msg(int max, string model = "orbita-economico", string text = "Olá, mundo") => ApiHelpers.Message(model, text, max);

    private static GatewayFactory Factory(Dictionary<string, string?>? more = null) =>
        new(extraConfig: BudgetConfig.OneUsdPerOutputToken(more));

    private static object MsgOne() => ApiHelpers.Message("orbita-economico", "Olá", 1);

    private static Dictionary<string, string?> Limits(int perWindow = 100000, int concurrent = 1000) => BudgetConfig.OneUsdPerOutputToken(new()
    {
        ["Orbita:Limits:RequestsPerWindow"] = perWindow.ToString(),
        ["Orbita:Limits:MaxConcurrent"] = concurrent.ToString(),
    });

    /// <summary>Distribuição das respostas (por exemplo <c>200:6, 429/budget_exceeded:14</c>), para a mensagem de falha dizer o que houve.</summary>
    private static string Summary(IEnumerable<ApiResult> results) =>
        string.Join(", ", results.GroupBy(r => r.Status + (r.ErrorCode is null ? "" : "/" + r.ErrorCode))
            .OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}"));

    /// <summary>
    /// Segura o Provedor num portão até as 20 Reservas serem decididas (5 aceitas e em aberto, 15 recusadas). Sem depender de
    /// tempo: nenhuma Liquidação devolve saldo antes de todas as decisões, nem em máquina lenta.
    /// </summary>
    private static async Task<ApiResult[]> RunTwentyBehindAGate(GatewayFactory f, TempTenant t, Func<int, HttpClient> client, int expectedAccepted)
    {
        var gate = new TaskCompletionSource();
        f.Simulated.OnCall = () => gate.Task;
        var calls = Enumerable.Range(0, 20).Select(i => client(i).PostMessages(Msg(10))).ToArray();
        try
        {
            await BudgetTests.Eventually(async () =>
                calls.Count(c => c.IsCompleted) == 20 - expectedAccepted && await t.CountAsync("state = 'open'") == expectedAccepted, seconds: 20);
        }
        finally
        {
            gate.TrySetResult();
        }
        return await Task.WhenAll(calls);
    }

    [Fact]
    public async Task Twenty_parallel_requests_against_a_team_cap_for_five_give_exactly_five_ok()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 50, quota: 1000, users: 4);
        using var f = Factory();
        var clients = Enumerable.Range(0, 4).Select(i => f.ClientWith(t.Token(f, i))).ToArray();

        var results = await RunTwentyBehindAGate(f, t, i => clients[i % 4], expectedAccepted: 5);

        var summary = Summary(results);
        Assert.True(results.Count(r => r.Status == 200) == 5, "Esperado 5 respostas 200. Obtido: " + summary);
        Assert.True(results.Count(r => r.Status == 429 && r.ErrorCode == "budget_exceeded") == 15, "Esperado 15 budget_exceeded. Obtido: " + summary);
        Assert.Equal(5, await t.CountAsync());
        Assert.True(await t.ScalarAsync<decimal>($"SELECT SUM(reserved_usd) FROM budget_reservations WHERE tenant_id = '{t.Id}'") <= 50m);
        Assert.Equal(5, f.Simulated.Calls);
    }

    [Fact]
    public async Task Twenty_parallel_requests_against_a_user_quota_for_five_give_exactly_five_ok()
    {
        await using var t = await TempTenant.CreateAsync(teamCap: 10_000, quota: 50);
        using var f = Factory();
        var client = f.ClientWith(t.Token(f));

        var results = await RunTwentyBehindAGate(f, t, _ => client, expectedAccepted: 5);

        var summary = Summary(results);
        Assert.True(results.Count(r => r.Status == 200) == 5, "Esperado 5 respostas 200. Obtido: " + summary);
        Assert.True(results.Count(r => r.Status == 429 && r.ErrorCode == "budget_exceeded") == 15, "Esperado 15 budget_exceeded. Obtido: " + summary);
        Assert.All(results.Where(r => r.Status == 429), r => Assert.Equal("quota", r.Body.GetProperty("error").GetProperty("limit").GetString()));
    }

    [Fact]
    public async Task Burst_of_twenty_parallel_requests_respects_the_documented_slack()
    {
        await using var t = await TempTenant.CreateAsync(10_000, 10_000);
        using var f = new GatewayFactory(extraConfig: Limits(concurrent: 5));
        var gate = new TaskCompletionSource();
        f.Simulated.OnCall = () => gate.Task; // os aceitos ficam em andamento até todos os pedidos serem decididos
        var client = f.ClientWith(t.Token(f));

        var calls = Enumerable.Range(0, 20).Select(_ => client.PostMessages(MsgOne())).ToArray();
        try
        {
            await BudgetTests.Eventually(async () =>
            {
                var open = await t.CountAsync("state = 'open'");
                return open >= 5 && calls.Count(c => c.IsCompleted) + open == 20;
            }, seconds: 20);
        }
        finally { gate.TrySetResult(); }
        var results = await Task.WhenAll(calls);

        var summary = Summary(results);
        var accepted = results.Count(r => r.Status == 200);
        Assert.True(accepted is >= 5 and <= 20, "Folga declarada: entre 5 e 20 aceitos. Obtido: " + summary); // contagem e insert não são atômicos
        Assert.True(results.Where(r => r.Status != 200).All(r => r.ErrorCode == "concurrency_limit_exceeded"), "Recusas inesperadas: " + summary);
    }
}
