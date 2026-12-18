using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Budget;

namespace Orbita.Gateway.Core.Providers;

/// <summary>
/// Entrega cada <see cref="IChatClient"/> já com timeout e retry (<see cref="ResilientChatClient"/>). A política de resiliência fica
/// aqui, na composição, e não no passo do pipeline: trocar por outra política não mexe em <c>ProviderCallStep</c>.
/// Não guarda estado entre Pedidos: o decorator é leve e nasce a cada <see cref="Get"/>.
/// </summary>
public sealed class ResilientChatClientFactory(IChatClientFactory inner, ResilienceOptions options, TimeProvider time) : IChatClientFactory
{
    public IReadOnlyCollection<string> RegisteredProviders => inner.RegisteredProviders;

    public IChatClient Get(string provider) => new ResilientChatClient(inner.Get(provider), options, time);
}
