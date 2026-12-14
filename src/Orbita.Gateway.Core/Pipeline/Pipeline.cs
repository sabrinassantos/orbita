using System.Diagnostics;
using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Costing;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Masking;
using Orbita.Gateway.Core.Providers;
using Orbita.Gateway.Core.Routing;
using Orbita.Gateway.Core.Telemetry;
using Orbita.Gateway.Core.Tenancy;

namespace Orbita.Gateway.Core.Pipeline;

/// <summary>Quem chama, vindo só do token assinado. A Frente é nula quando o <c>azp</c> não está na tabela.</summary>
public sealed record Caller(string TenantId, string Sub, string? Frente);

/// <summary>Pedido já no modelo canônico (tipos do Microsoft.Extensions.AI), sem campos de nenhum formato de entrada.</summary>
public sealed class MessageRequest
{
    public string? Model { get; init; }
    public bool Stream { get; init; }
    public IList<ChatMessage> Messages { get; init; } = [];
    public ChatOptions Options { get; init; } = new();
    public bool HasUnsupportedContent { get; init; }

    /// <summary>O pedido traz ao menos uma definição de <c>tools</c>. No MVA serve só de sinal da Rota.</summary>
    public bool HasTools { get; init; }
}

public sealed class RequestContext(string requestId, Caller caller, MessageRequest request)
{
    public string RequestId { get; } = requestId;
    public Caller Caller { get; } = caller;
    public MessageRequest Request { get; } = request;

    public UserInfo? User { get; set; }
    /// <summary>
    /// O alias pedido, só depois de reconhecido (<c>orbita-auto</c> ou um alias do Catálogo). O campo <c>model</c> do cliente é texto livre:
    /// telemetria e log usam este valor, nunca o texto cru, para que um <c>model</c> com conteúdo não vaze (ver <see cref="TelemetryLabels.UnknownAlias"/>).
    /// </summary>
    public string? RequestedAlias { get; set; }

    public ModelDefinition? Model { get; set; }
    public RouteDecision? Route { get; set; }
    public int? EstimatedInputTokens { get; set; }
    public ChatResponse? Response { get; set; }
    public TokenUsage? Usage { get; set; }
    public decimal? Cost { get; set; }

    /// <summary>Reserva de orçamento do pedido, até ser liquidada ou liberada.</summary>
    public ReservationRef? Reservation { get; set; }
    public decimal? ReservedUsd { get; set; }
    public BudgetWarning? BudgetWarning { get; set; }

    /// <summary>A Liquidação (ou liberação) e a linha de auditoria não foram gravadas (falham juntas): o custo não entra no gasto e a Reserva vence sozinha.</summary>
    public bool AuditNotRecorded { get; set; }

    /// <summary>Mapa de tokens do Mascaramento deste Pedido (só em memória, nunca persistido).</summary>
    public MaskSession? Masking { get; set; }

    /// <summary>Instante em que o Gateway recebeu o Pedido (UTC); vai para o <c>timestamp</c> da auditoria.</summary>
    public DateTimeOffset? ReceivedAt { get; set; }
}

public static class RequestContextAudit
{
    /// <summary>Monta a linha de auditoria do Pedido a partir do que o contexto já sabe. Só metadados: nenhum campo guarda conteúdo.</summary>
    public static AuditRecord ToAuditRecord(this RequestContext context, CanonicalError? error, DateTimeOffset fallbackTimestamp) => new(
        context.Caller.TenantId,
        context.RequestId,
        context.ReceivedAt ?? fallbackTimestamp,
        context.User?.Team.Id,
        context.User?.Sub,
        context.Caller.Frente,
        context.Route?.Alias,
        context.Model?.Provider,
        context.Model?.UpstreamModel,
        context.Route?.Reason,
        ClampToInt(context.Usage?.InputTokens),
        ClampToInt(context.Usage?.OutputTokens),
        error is null ? context.Cost : null,
        AuditOutcome.Status(error),
        error?.Code,
        context.Masking?.Counts ?? new Dictionary<string, int>());

    private static int? ClampToInt(long? value) => value is { } v ? (int)Math.Min(int.MaxValue, v) : null;
}

/// <summary>Passo do pipeline. Devolve <c>null</c> para seguir ou um erro canônico para interromper.</summary>
public interface IPipelineStep
{
    Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Executa os passos na ordem registrada e entrega o desfecho ao <see cref="RequestCloser"/>, que fecha o Pedido num só lugar
/// (Liquidação ou liberação da Reserva mais a linha de auditoria). Cobre erro, exceção e cancelamento.
/// </summary>
public sealed class MessagePipeline(IEnumerable<IPipelineStep> steps, RequestCloser closer, TimeProvider time)
{
    private readonly IReadOnlyList<IPipelineStep> _steps = steps.ToList();

    public async Task<CanonicalError?> RunAsync(RequestContext context, CancellationToken cancellationToken = default)
    {
        context.ReceivedAt ??= time.GetUtcNow();
        using var activity = OrbitaTelemetry.Source.StartActivity(TelemetrySpans.Request, ActivityKind.Internal);
        CanonicalError? error = null;
        Exception? thrown = null;
        try
        {
            foreach (var step in _steps)
            {
                error = await step.ExecuteAsync(context, cancellationToken);
                if (error is not null) break;
            }
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            error = CanonicalError.ClientCancelled();
            thrown = ex;
        }
        catch (Exception ex)
        {
            error = CanonicalError.Internal();
            thrown = ex;
        }

        var final = await FinishAsync(context, error, activity);
        if (thrown is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(thrown).Throw();
        return final;
    }

    /// <summary>Audita o Pedido que falhou antes do pipeline (por exemplo, corpo malformado). Devolve o erro a responder.</summary>
    public async Task<CanonicalError> CloseFailedAsync(RequestContext context, CanonicalError error)
    {
        context.ReceivedAt ??= time.GetUtcNow();
        using var activity = OrbitaTelemetry.Source.StartActivity(TelemetrySpans.Request, ActivityKind.Internal);
        return (await FinishAsync(context, error, activity))!;
    }

    /// <summary>Fecha o Pedido e só então grava a telemetria, com o desfecho final (o fechamento pode trocar o erro por <c>audit_unavailable</c>).</summary>
    private async Task<CanonicalError?> FinishAsync(RequestContext context, CanonicalError? error, Activity? activity)
    {
        var final = await closer.CloseAsync(context, error);
        OrbitaTelemetry.RecordRequest(context, final, time.GetUtcNow() - context.ReceivedAt!.Value, activity);
        return final;
    }
}

public sealed class ResolveUserStep(IUserDirectory directory) : IPipelineStep
{
    public async Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        context.User = await directory.FindAsync(context.Caller.TenantId, context.Caller.Sub, cancellationToken);
        return context.User is null ? CanonicalError.UserNotProvisioned() : null;
    }
}

/// <summary>Streaming fora do MVA: recusa logo depois da autenticação, antes de alias e Plano.</summary>
public sealed class StreamingStep : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken) =>
        Task.FromResult(context.Request.Stream ? CanonicalError.StreamingNotSupported() : null);
}

public sealed class ValidateRequestStep : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var r = context.Request;
        if (string.IsNullOrWhiteSpace(r.Model)) return Invalid("O campo 'model' é obrigatório.");
        if (r.Messages.Count == 0) return Invalid("O campo 'messages' é obrigatório.");
        if (r.Options.MaxOutputTokens is null or <= 0) return Invalid("O campo 'max_tokens' é obrigatório e deve ser positivo.");
        return Task.FromResult(r.HasUnsupportedContent ? CanonicalError.UnsupportedContent() : (CanonicalError?)null);

        static Task<CanonicalError?> Invalid(string message) => Task.FromResult<CanonicalError?>(CanonicalError.InvalidRequest(message));
    }
}

/// <summary>Chama o Provedor por <see cref="IChatClient"/>, normaliza o uso e calcula o custo pelo Catálogo.</summary>
public sealed class ProviderCallStep(IChatClientFactory clients, ResilienceOptions resilience, TimeProvider time) : IPipelineStep
{
    public async Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var model = context.Model!;
        var options = context.Request.Options.Clone();
        options.ModelId = model.UpstreamModel;

        ChatResponse response;
        using var span = OrbitaTelemetry.StartProviderCall(model.Provider, model.UpstreamModel);
        try
        {
            var client = new ResilientChatClient(clients.Get(model.Provider), resilience, time);
            response = await client.GetResponseAsync(context.Request.Messages, options, cancellationToken);
        }
        catch (CanonicalErrorException ex)
        {
            return ex.Error;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A resiliência (timeout e retry) vem do ResilientChatClient; a liberação da Reserva, do pipeline.
            return CanonicalError.ProviderError();
        }

        context.Response = response;
        context.Usage = UsageNormalizer.Normalize(response.Usage);
        context.Cost = CostCalculator.Cost(model, context.Usage);
        return null;
    }
}

/// <summary>Uso de tokens no vocabulário do IChatClient, aceitando provedores que o reportam em contadores extras.</summary>
public static class UsageNormalizer
{
    public static TokenUsage Normalize(UsageDetails? usage)
    {
        if (usage is null) return new TokenUsage(0, 0);
        long Extra(string key) => usage.AdditionalCounts is not null && usage.AdditionalCounts.TryGetValue(key, out var v) ? v : 0;
        return new TokenUsage(
            usage.InputTokenCount ?? Extra("prompt_tokens"),
            usage.OutputTokenCount ?? Extra("completion_tokens"),
            Extra("cache_read_input_tokens") + Extra("cache_creation_input_tokens"));
    }
}
