using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Audit;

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
