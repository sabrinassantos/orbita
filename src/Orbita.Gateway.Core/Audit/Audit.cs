using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Audit;

/// <summary>Opções <c>Orbita:Audit</c>.</summary>
public sealed class AuditOptions
{
    public const string Section = "Orbita:Audit";

    /// <summary>Pausa entre a primeira gravação que falhou e a segunda tentativa (só Pedido que chamou o Provedor).</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(50);

    public IReadOnlyList<string> Validate() =>
        RetryDelay < TimeSpan.Zero ? [$"{Section}:RetryDelay não pode ser negativo."] : [];
}

public static class AuditStatus
{
    public const string Ok = "ok";
    public const string Blocked = "bloqueado";
    public const string Failed = "erro";
}

/// <summary>Como uma falha ao gravar a auditoria afeta o Pedido (ADR-004 e decisões da change <c>gateway-audit-pii</c>).</summary>
public enum AuditFailurePolicy
{
    /// <summary>Provedor nunca chamado (<c>400</c>, <c>403</c>, <c>429</c> de limites e orçamento): falha fechada, <c>503</c>, sem nova tentativa.</summary>
    FailClosed,

    /// <summary>Provedor chamado (<c>200</c>, <c>502</c>, <c>504</c>, <c>provider_rate_limited</c>, cancelamento): uma nova tentativa e, persistindo, o desfecho original com a contingência.</summary>
    RetryThenOriginal,
}

/// <summary>Função pura: status e política de falha a partir do desfecho do Pedido.</summary>
public static class AuditOutcome
{
    public static string Status(CanonicalError? error)
    {
        if (error is null) return AuditStatus.Ok;
        return IsProviderSide(error) ? AuditStatus.Failed : AuditStatus.Blocked;
    }

    public static AuditFailurePolicy Policy(CanonicalError? error) =>
        error is null || IsProviderSide(error) ? AuditFailurePolicy.RetryThenOriginal : AuditFailurePolicy.FailClosed;

    // erro (e não bloqueado): 5xx, limite do Provedor e cancelamento do cliente.
    private static bool IsProviderSide(CanonicalError error) =>
        error.Status >= 500 || error.Code is ErrorCodes.ProviderRateLimited or ErrorCodes.ClientCancelled;
}

/// <summary>Uma linha da Trilha de auditoria. Só metadados: nenhum campo guarda texto de prompt, resposta ou mensagem de erro.</summary>
public sealed record AuditRecord(
    string TenantId,
    string RequestId,
    DateTimeOffset Timestamp,
    Guid? TeamId,
    string? UserId,
    string? Frente,
    string? Alias,
    string? Provider,
    string? UpstreamModel,
    string? RouteReason,
    int? TokensIn,
    int? TokensOut,
    decimal? CostUsd,
    string Status,
    string? ErrorCode,
    IReadOnlyDictionary<string, int> MaskedCounts);

/// <summary>
/// Registro de contingência: a linha de auditoria não pôde ser gravada num Pedido que chamou o Provedor. A implementação
/// (na Api) escreve um log crítico com o marcador <c>audit_contingency</c>, só com metadados, e nunca conteúdo.
/// </summary>
public interface IAuditContingencyReporter
{
    void Report(AuditRecord record, Exception failure);
}
