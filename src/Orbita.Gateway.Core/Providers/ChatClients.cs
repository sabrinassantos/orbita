using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Orbita.Gateway.Core.Providers;

/// <summary>Resolve o <see cref="IChatClient"/> pela chave do provedor que vem do Catálogo (ADR-001).</summary>
public interface IChatClientFactory
{
    IReadOnlyCollection<string> RegisteredProviders { get; }
    IChatClient Get(string provider);
}

public sealed class ChatClientFactory(IServiceProvider services, IEnumerable<ProviderRegistration> registrations) : IChatClientFactory
{
    private readonly HashSet<string> _providers = registrations.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);

    public IReadOnlyCollection<string> RegisteredProviders => _providers;

    public IChatClient Get(string provider) =>
        _providers.Contains(provider)
            ? services.GetRequiredKeyedService<IChatClient>(provider)
            : throw new InvalidOperationException($"Provedor '{provider}' sem adaptador registrado.");
}

/// <summary>Cada adaptador registra uma destas, para o núcleo saber quais provedores existem.</summary>
public sealed record ProviderRegistration(string Key);

public static class ProviderServiceCollectionExtensions
{
    /// <summary>Registra um <see cref="IChatClient"/> por chave e a lista de provedores disponíveis.</summary>
    public static IServiceCollection AddChatClientProvider(this IServiceCollection services, string key, Func<IServiceProvider, IChatClient> factory)
    {
        services.AddKeyedSingleton<IChatClient>(key, (sp, _) => factory(sp));
        services.AddSingleton(new ProviderRegistration(key));
        return services;
    }
}
