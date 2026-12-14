using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Providers;
using Orbita.Gateway.Core.Tenancy;
using Orbita.Providers.Simulated;

namespace Orbita.Gateway.UnitTests.Core;

public class PipelineAndErrorTests
{
    private sealed class Recorder(string name, List<string> order, CanonicalError? fail = null) : IPipelineStep
    {
        public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken ct)
        {
            order.Add(name);
            return Task.FromResult(fail);
        }
    }

    private static RequestContext Context() => new("req_1", new Caller("vertice", "s", null), new MessageRequest());

    [Fact]
    public async Task Steps_run_in_registration_order()
    {
        var order = new List<string>();
        var pipeline = TestPipelines.Create([new Recorder("a", order), new Recorder("b", order), new Recorder("c", order)], new UnusedLedger());

        Assert.Null(await pipeline.RunAsync(Context()));
        Assert.Equal(["a", "b", "c"], order);
    }

    [Fact]
    public async Task An_error_stops_the_sequence()
    {
        var order = new List<string>();
        var pipeline = TestPipelines.Create([new Recorder("a", order), new Recorder("b", order, CanonicalError.UnknownModel("x")), new Recorder("c", order)], new UnusedLedger());

        var error = await pipeline.RunAsync(Context());

        Assert.Equal("unknown_model", error!.Code);
        Assert.Equal(["a", "b"], order);
    }

    [Theory]
    [InlineData(400, "unknown_model")]
    [InlineData(400, "streaming_not_supported")]
    [InlineData(400, "invalid_request")]
    [InlineData(400, "unsupported_content")]
    [InlineData(401, "unauthenticated")]
    [InlineData(403, "alias_not_allowed")]
    [InlineData(403, "user_not_provisioned")]
    [InlineData(502, "provider_error")]
    [InlineData(503, "service_unavailable")]
    [InlineData(504, "provider_timeout")]
    public void Canonical_errors_have_stable_status_and_code(int status, string code)
    {
        var all = new[]
        {
            CanonicalError.UnknownModel("x"), CanonicalError.StreamingNotSupported(), CanonicalError.InvalidRequest("m"),
            CanonicalError.UnsupportedContent(), CanonicalError.Unauthenticated(), CanonicalError.AliasNotAllowed("x"),
            CanonicalError.UserNotProvisioned(), CanonicalError.ProviderError(), CanonicalError.ServiceUnavailable(), CanonicalError.ProviderTimeout(),
        };
        Assert.Contains(all, e => e.Status == status && e.Code == code);
    }

    [Fact]
    public void Chat_client_factory_resolves_by_key_and_rejects_unknown_provider()
    {
        var services = new ServiceCollection().AddSimulatedProvider("simulated");
        services.AddSingleton<IChatClientFactory, ChatClientFactory>();
        using var sp = services.BuildServiceProvider();
        var factory = sp.GetRequiredService<IChatClientFactory>();

        Assert.Equal(["simulated"], factory.RegisteredProviders);
        Assert.IsType<SimulatedChatClient>(factory.Get("simulated"));
        Assert.Throws<InvalidOperationException>(() => factory.Get("openai"));
    }

    [Fact]
    public async Task Provider_call_step_computes_cost_in_the_core_ignoring_anything_from_the_adapter()
    {
        var services = new ServiceCollection().AddSimulatedProvider("simulated");
        services.AddSingleton<IChatClientFactory, ChatClientFactory>();
        using var sp = services.BuildServiceProvider();

        var model = new ModelDefinition("orbita-economico", "simulated", "up", 1000m, 2000m, 1000, null, false);
        var request = new MessageRequest
        {
            Messages = [new ChatMessage(ChatRole.User, "um dois três quatro")],
            Options = new ChatOptions { MaxOutputTokens = 50 },
        };
        var context = new RequestContext("req_1", new Caller("vertice", "s", null), request) { Model = model };

        var error = await new ProviderCallStep(sp.GetRequiredService<IChatClientFactory>(), new Orbita.Gateway.Core.Budget.ResilienceOptions(), TimeProvider.System).ExecuteAsync(context, default);

        Assert.Null(error);
        Assert.Equal(4, context.Usage!.InputTokens);
        Assert.Equal(4 * 1000m / 1_000_000m + context.Usage.OutputTokens * 2000m / 1_000_000m, context.Cost);
    }

    [Fact]
    public async Task Unexpected_provider_exception_becomes_provider_error_not_a_crash()
    {
        var options = new SimulatedOptions();
        var services = new ServiceCollection().AddChatClientProvider("boom", _ => new ThrowingClient());
        services.AddSingleton<IChatClientFactory, ChatClientFactory>();
        using var sp = services.BuildServiceProvider();
        var context = new RequestContext("req_1", new Caller("v", "s", null), new MessageRequest())
        {
            Model = new ModelDefinition("a", "boom", "m", 1, 1, 1, null, false),
        };

        var error = await new ProviderCallStep(sp.GetRequiredService<IChatClientFactory>(), new Orbita.Gateway.Core.Budget.ResilienceOptions(), TimeProvider.System).ExecuteAsync(context, default);

        Assert.Equal("provider_error", error!.Code);
        _ = options;
    }

    private sealed class ThrowingClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> m, ChatOptions? o = null, CancellationToken c = default) => throw new HttpRequestException("falha");
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> m, ChatOptions? o = null, CancellationToken c = default) => throw new NotSupportedException();
        public object? GetService(Type t, object? k = null) => null;
        public void Dispose() { }
    }
}

/// <summary>Ledger que não reserva nada: os testes de ordem do pipeline só precisam de um fechamento que não falhe.</summary>
internal sealed class UnusedLedger : Orbita.Gateway.Core.Budget.IBudgetLedger
{
    public Task<Orbita.Gateway.Core.Budget.ReserveResult> ReserveAsync(Orbita.Gateway.Core.Budget.ReserveRequest request, CancellationToken ct) => throw new NotSupportedException();
    // O pipeline sempre fecha o Pedido com a linha de auditoria; os testes de ordem não olham para ela.
    public Task SettleAsync(Orbita.Gateway.Core.Budget.ReservationRef reservation, decimal costUsd, Orbita.Gateway.Core.Audit.AuditRecord audit, CancellationToken ct) => Task.CompletedTask;
    public Task ReleaseAsync(Orbita.Gateway.Core.Budget.ReservationRef reservation, Orbita.Gateway.Core.Audit.AuditRecord audit, CancellationToken ct) => Task.CompletedTask;
    public Task RecordAuditAsync(string tenantId, Orbita.Gateway.Core.Audit.AuditRecord audit, CancellationToken ct) => Task.CompletedTask;
    public Task<Orbita.Gateway.Core.Budget.UsageSnapshot> GetUsageAsync(string t, string u, Guid team, decimal q, decimal c, CancellationToken ct) => throw new NotSupportedException();
}
