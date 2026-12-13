using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Costing;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Providers;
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
}

public sealed class RequestContext(string requestId, Caller caller, MessageRequest request)
{
    public string RequestId { get; } = requestId;
    public Caller Caller { get; } = caller;
    public MessageRequest Request { get; } = request;

    public UserInfo? User { get; set; }
    public ModelDefinition? Model { get; set; }
    public ChatResponse? Response { get; set; }
    public TokenUsage? Usage { get; set; }
    public decimal? Cost { get; set; }
}

/// <summary>Passo do pipeline. Devolve <c>null</c> para seguir ou um erro canônico para interromper.</summary>
public interface IPipelineStep
{
    Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken);
}

/// <summary>Executa os passos na ordem registrada. As próximas changes inserem rota, orçamento, PII e auditoria.</summary>
public sealed class MessagePipeline(IEnumerable<IPipelineStep> steps)
{
    private readonly IReadOnlyList<IPipelineStep> _steps = steps.ToList();

    public async Task<CanonicalError?> RunAsync(RequestContext context, CancellationToken cancellationToken = default)
    {
        foreach (var step in _steps)
        {
            var error = await step.ExecuteAsync(context, cancellationToken);
            if (error is not null) return error;
        }
        return null;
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
        CanonicalError? error =
            string.IsNullOrWhiteSpace(r.Model) ? CanonicalError.InvalidRequest("O campo 'model' é obrigatório.") :
            r.Messages.Count == 0 ? CanonicalError.InvalidRequest("O campo 'messages' é obrigatório.") :
            r.Options.MaxOutputTokens is null or <= 0 ? CanonicalError.InvalidRequest("O campo 'max_tokens' é obrigatório e deve ser positivo.") :
            r.HasUnsupportedContent ? CanonicalError.UnsupportedContent() : null;
        return Task.FromResult(error);
    }
}

public sealed class AliasStep(ICatalogStore catalog) : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var alias = context.Request.Model!;
        context.Model = catalog.Find(alias);
        return Task.FromResult(context.Model is null ? CanonicalError.UnknownModel(alias) : null);
    }
}

public sealed class PlanStep : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var alias = context.Model!.Alias;
        return Task.FromResult(context.User!.Plan.AllowedAliases.Contains(alias) ? null : CanonicalError.AliasNotAllowed(alias));
    }
}

/// <summary>Chama o Provedor por <see cref="IChatClient"/>, normaliza o uso e calcula o custo pelo Catálogo.</summary>
public sealed class ProviderCallStep(IChatClientFactory clients) : IPipelineStep
{
    public async Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var model = context.Model!;
        var options = context.Request.Options.Clone();
        options.ModelId = model.UpstreamModel;

        ChatResponse response;
        try
        {
            response = await clients.Get(model.Provider).GetResponseAsync(context.Request.Messages, options, cancellationToken);
        }
        catch (CanonicalErrorException ex)
        {
            return ex.Error;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Retry, timeout e liberação de Reserva chegam com a change gateway-budget.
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
            usage.OutputTokenCount ?? Extra("completion_tokens"));
    }
}
