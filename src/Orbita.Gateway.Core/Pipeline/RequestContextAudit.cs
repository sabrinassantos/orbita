using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Pipeline;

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
