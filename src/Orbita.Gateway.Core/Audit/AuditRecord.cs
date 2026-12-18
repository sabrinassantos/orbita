namespace Orbita.Gateway.Core.Audit;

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
