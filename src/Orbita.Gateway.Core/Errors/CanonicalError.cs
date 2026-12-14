namespace Orbita.Gateway.Core.Errors;

/// <summary>
/// Erro canônico do núcleo: só status e código estável. O núcleo nunca monta o JSON de nenhum formato;
/// a borda de cada formato de entrada converte. Testes e auditoria dependem do código, nunca da mensagem.
/// </summary>
/// <param name="RetryAfterSeconds">Espera sugerida ao cliente (header <c>retry-after</c>) ou, em erro do Provedor, a espera pedida por ele.</param>
/// <param name="Retryable">Só erro do Provedor: falha transitória (conexão, 429, 5xx) que a resiliência pode repetir uma vez.</param>
/// <param name="Limit">Só <c>budget_exceeded</c>: qual limite barrou (<c>quota</c> ou <c>team_cap</c>).</param>
public sealed record CanonicalError(int Status, string Code, string Message, int? RetryAfterSeconds = null, bool Retryable = false, string? Limit = null)
{
    public static CanonicalError Unauthenticated(string message = "Credenciais ausentes ou inválidas.") => new(401, ErrorCodes.Unauthenticated, message);
    public static CanonicalError UserNotProvisioned() => new(403, ErrorCodes.UserNotProvisioned, "Usuário não provisionado neste tenant.");
    public static CanonicalError InvalidRequest(string message) => new(400, ErrorCodes.InvalidRequest, message);
    public static CanonicalError UnknownModel(string alias) => new(400, ErrorCodes.UnknownModel, $"Alias de modelo desconhecido: '{alias}'.");
    public static CanonicalError StreamingNotSupported() => new(400, ErrorCodes.StreamingNotSupported, "Streaming não é suportado nesta versão.");
    public static CanonicalError UnsupportedContent() => new(400, ErrorCodes.UnsupportedContent, "Só blocos de texto são suportados.");
    public static CanonicalError ContextTooLarge(int estimated, int max) => new(400, ErrorCodes.ContextTooLarge, $"O prompt estimado ({estimated} tokens) passa do limite de entrada do modelo ({max}).");
    public static CanonicalError AliasNotAllowed(string alias) => new(403, ErrorCodes.AliasNotAllowed, $"O Plano do usuário não permite o alias '{alias}'.");
    public static CanonicalError ProviderError(bool retryable = false) => new(502, ErrorCodes.ProviderError, "Erro no provedor do modelo.", Retryable: retryable);
    public static CanonicalError ProviderRateLimited(int? retryAfterSeconds = null) =>
        new(429, ErrorCodes.ProviderRateLimited, "O provedor do modelo limitou a vazão. Tente novamente em instantes.", retryAfterSeconds, Retryable: true);
    public static CanonicalError BudgetExceeded(Budget.BudgetLimit limit) =>
        new(429, ErrorCodes.BudgetExceeded,
            limit == Budget.BudgetLimit.Quota ? "A Cota mensal do usuário foi esgotada." : "O Teto mensal da equipe foi esgotado.",
            Limit: Budget.BudgetLimitNames.Of(limit));
    public static CanonicalError RateLimited(int retryAfterSeconds) =>
        new(429, ErrorCodes.RateLimited, "Muitos pedidos em pouco tempo. Aguarde e tente novamente.", retryAfterSeconds);
    public static CanonicalError ConcurrencyLimitExceeded() =>
        new(429, ErrorCodes.ConcurrencyLimitExceeded, "Há pedidos demais em andamento para este usuário.");
    public static CanonicalError ProviderTimeout() => new(504, ErrorCodes.ProviderTimeout, "O provedor do modelo não respondeu a tempo.");
    /// <summary>Só o Pedido bloqueado (Provedor não chamado) vira este erro quando a trilha de auditoria não grava (falha fechada).</summary>
    public static CanonicalError AuditUnavailable() => new(503, ErrorCodes.AuditUnavailable, "Serviço temporariamente indisponível. Tente novamente em instantes.");
    /// <summary>Só para a auditoria: o cliente desistiu do Pedido. Ninguém recebe esta resposta.</summary>
    public static CanonicalError ClientCancelled() => new(499, ErrorCodes.ClientCancelled, "O cliente cancelou o pedido.");
    /// <summary>Só para a auditoria: exceção inesperada num passo do pipeline.</summary>
    public static CanonicalError Internal() => new(500, ErrorCodes.InternalError, "Erro interno.");
    public static CanonicalError ServiceUnavailable() => new(503, ErrorCodes.ServiceUnavailable, "Serviço indisponível.");
}

/// <summary>Códigos estáveis dos erros canônicos: testes, auditoria e clientes dependem deles, nunca do texto.</summary>
public static class ErrorCodes
{
    public const string Unauthenticated = "unauthenticated";
    public const string UserNotProvisioned = "user_not_provisioned";
    public const string InvalidRequest = "invalid_request";
    public const string UnknownModel = "unknown_model";
    public const string StreamingNotSupported = "streaming_not_supported";
    public const string UnsupportedContent = "unsupported_content";
    public const string ContextTooLarge = "context_too_large";
    public const string AliasNotAllowed = "alias_not_allowed";
    public const string ProviderError = "provider_error";
    public const string ProviderRateLimited = "provider_rate_limited";
    public const string BudgetExceeded = "budget_exceeded";
    public const string RateLimited = "rate_limited";
    public const string ConcurrencyLimitExceeded = "concurrency_limit_exceeded";
    public const string ProviderTimeout = "provider_timeout";
    public const string AuditUnavailable = "audit_unavailable";
    public const string ClientCancelled = "client_cancelled";
    public const string InternalError = "internal_error";
    public const string ServiceUnavailable = "service_unavailable";
}

/// <summary>Lançada pelos adaptadores de provedor para devolver um erro já no vocabulário canônico.</summary>
public sealed class CanonicalErrorException(CanonicalError error) : Exception(error.Message)
{
    public CanonicalError Error { get; } = error;
}
