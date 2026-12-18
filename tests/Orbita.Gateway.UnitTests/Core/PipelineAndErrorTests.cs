using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Providers;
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

        var error = await new ProviderCallStep(new ResilientChatClientFactory(sp.GetRequiredService<IChatClientFactory>(), new Orbita.Gateway.Core.Budget.ResilienceOptions(), TimeProvider.System), NullLogger<ProviderCallStep>.Instance).ExecuteAsync(context, default);
        Assert.Null(error);
        Assert.Null(context.Cost); // o passo do provedor só guarda a resposta
        Assert.Null(await new CostStep().ExecuteAsync(context, default));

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

        var error = await new ProviderCallStep(new ResilientChatClientFactory(sp.GetRequiredService<IChatClientFactory>(), new Orbita.Gateway.Core.Budget.ResilienceOptions(), TimeProvider.System), NullLogger<ProviderCallStep>.Instance).ExecuteAsync(context, default);

        Assert.Equal("provider_error", error!.Code);
        _ = options;
    }

    [Fact]
    public void Resilient_factory_hands_out_the_client_wrapped_with_timeout_and_retry()
    {
        var services = new ServiceCollection().AddSimulatedProvider("simulated");
        services.AddSingleton<IChatClientFactory, ChatClientFactory>();
        using var sp = services.BuildServiceProvider();
        var factory = new ResilientChatClientFactory(
            sp.GetRequiredService<IChatClientFactory>(), new Orbita.Gateway.Core.Budget.ResilienceOptions(), TimeProvider.System);

        Assert.Equal(["simulated"], factory.RegisteredProviders);
        Assert.IsType<ResilientChatClient>(factory.Get("simulated"));
        Assert.Throws<InvalidOperationException>(() => factory.Get("openai"));
    }

    [Fact]
    public async Task Unexpected_provider_exception_marks_the_span_and_the_log_with_the_type_only_never_the_message()
    {
        // O listener é global ao processo: só entram os spans deste provedor, de nome único, para testes em paralelo não interferirem.
        const string provider = "boom-span";
        var spans = new System.Collections.Concurrent.ConcurrentQueue<System.Diagnostics.Activity>();
        using var listener = new System.Diagnostics.ActivityListener
        {
            ShouldListenTo = source => source.Name == Orbita.Gateway.Core.Telemetry.OrbitaTelemetry.Name,
            Sample = (ref System.Diagnostics.ActivityCreationOptions<System.Diagnostics.ActivityContext> _) => System.Diagnostics.ActivitySamplingResult.AllData,
            ActivityStopped = a => { if (a.GetTagItem("orbita.provider") as string == provider) spans.Enqueue(a); },
        };
        System.Diagnostics.ActivitySource.AddActivityListener(listener);

        var services = new ServiceCollection().AddChatClientProvider(provider, _ => new ThrowingClient());
        services.AddSingleton<IChatClientFactory, ChatClientFactory>();
        using var sp = services.BuildServiceProvider();
        var context = new RequestContext("req_1", new Caller("v", "s", null), new MessageRequest())
        {
            Model = new ModelDefinition("a", provider, "m", 1, 1, 1, null, false),
        };

        var log = new CapturingLogger();
        var error = await new ProviderCallStep(sp.GetRequiredService<IChatClientFactory>(), log).ExecuteAsync(context, default);

        Assert.Equal("provider_error", error!.Code);
        var entry = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal($"provider_call_failed request_id=req_1 provider={provider} exception_type={nameof(HttpRequestException)}", entry.Message);
        Assert.Null(entry.Exception); // nem a mensagem nem a pilha: podem carregar trecho do corpo do Pedido
        Assert.DoesNotContain("falha", entry.Message);
        var span = Assert.Single(spans.ToArray(), a => a.OperationName == Orbita.Gateway.Core.Telemetry.TelemetrySpans.ProviderCall);
        Assert.Equal(nameof(HttpRequestException), span.GetTagItem(Orbita.Gateway.Core.Telemetry.TelemetrySpans.ExceptionTypeTag));
        Assert.Equal(System.Diagnostics.ActivityStatusCode.Error, span.Status);
        Assert.DoesNotContain(span.TagObjects, t => t.Value?.ToString()?.Contains("falha") == true);
    }

    [Fact]
    public async Task Tools_never_reach_the_provider_whatever_the_adapter()
    {
        var recorder = new RecordingClient();
        var services = new ServiceCollection().AddChatClientProvider("rec-tools", _ => recorder);
        services.AddSingleton<IChatClientFactory, ChatClientFactory>();
        using var sp = services.BuildServiceProvider();
        var request = new MessageRequest();
        request.Options.Tools = [AIFunctionFactory.Create(() => "x", "buscar_ata")];
        request.Options.ToolMode = ChatToolMode.RequireAny;
        var context = new RequestContext("req_1", new Caller("v", "s", null), request)
        {
            Model = new ModelDefinition("a", "rec-tools", "m-up", 1, 1, 1, null, false),
        };

        var error = await new ProviderCallStep(sp.GetRequiredService<IChatClientFactory>(), NullLogger<ProviderCallStep>.Instance).ExecuteAsync(context, default);

        Assert.Null(error);
        Assert.Null(recorder.Options!.Tools);
        Assert.Null(recorder.Options.ToolMode);
        Assert.Equal("m-up", recorder.Options.ModelId);
        Assert.NotNull(request.Options.Tools); // o pedido original não é alterado: a Rota já usou o sinal
    }

    private sealed class RecordingClient : IChatClient
    {
        public ChatOptions? Options { get; private set; }
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> m, ChatOptions? o = null, CancellationToken c = default)
        {
            Options = o;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
        }
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> m, ChatOptions? o = null, CancellationToken c = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class CapturingLogger : ILogger<ProviderCallStep>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception), exception));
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
