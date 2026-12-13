namespace Orbita.Gateway.Core.Features;

/// <summary>
/// Costura das feature flags (ADR-001, "preparação para escalar"). O núcleo só conhece esta interface;
/// a implementação (Microsoft.FeatureManagement) fica na Api. Assíncrona porque o filtro por Tenant e Plano
/// da Fase 2 vai precisar de I/O.
/// </summary>
public interface IFeatureFlags
{
    ValueTask<bool> IsEnabledAsync(Feature feature, CancellationToken cancellationToken = default);
}
