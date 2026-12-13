using Microsoft.FeatureManagement;
using Orbita.Gateway.Core.Features;

namespace Orbita.Gateway.Api;

/// <summary>
/// <see cref="IFeatureFlags"/> sobre Microsoft.FeatureManagement, lendo a seção <c>FeatureManagement</c>.
/// Sem cache próprio: o valor vem da configuração a cada consulta.
/// </summary>
public sealed class ConfigurationFeatureFlags(IFeatureManager manager) : IFeatureFlags
{
    public ValueTask<bool> IsEnabledAsync(Feature feature, CancellationToken cancellationToken = default)
    {
        // Valor fora do enum (cast inválido) é erro de programação: o FeatureManagement devolveria falso e desligaria
        // o bloqueio ou o mascaramento em silêncio.
        if (!Enum.IsDefined(feature))
            throw new ArgumentOutOfRangeException(nameof(feature), feature, "Feature flag desconhecida.");
        return new ValueTask<bool>(manager.IsEnabledAsync(feature.ToString(), cancellationToken));
    }
}
