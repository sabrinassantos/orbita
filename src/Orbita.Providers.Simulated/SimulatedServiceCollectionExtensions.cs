using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Orbita.Gateway.Core.Providers;

namespace Orbita.Providers.Simulated;

public static class SimulatedServiceCollectionExtensions
{
    /// <summary>Registra o Simulated como provedor <paramref name="key"/> (padrão <c>simulated</c>).</summary>
    public static IServiceCollection AddSimulatedProvider(this IServiceCollection services, string key = "simulated", SimulatedOptions? options = null)
    {
        var shared = options ?? new SimulatedOptions();
        return services.AddChatClientProvider(key, _ => new SimulatedChatClient(shared));
    }
}
