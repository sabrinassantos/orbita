namespace Orbita.Evals;

/// <summary>Evals medem qualidade de modelo real: contra o Simulated (resposta fixa) não medem nada, então a rodada é recusada.</summary>
public static class ProviderGuard
{
    public const string Required = "anthropic";

    /// <summary>Devolve a mensagem de recusa, ou <c>null</c> se a rodada pode seguir.</summary>
    public static string? Check(Func<string, string?> env, bool allowSimulated)
    {
        if (allowSimulated) return null;
        foreach (var (alias, variable) in new[]
                 {
                     (Aliases.Economico, "ORBITA_ECONOMICO_PROVIDER"),
                     (Aliases.Premium, "ORBITA_PREMIUM_PROVIDER"),
                 })
        {
            var provider = env(variable);
            if (!string.Equals(provider, Required, StringComparison.OrdinalIgnoreCase))
                return $"O alias {alias} não usa o provedor real ({variable}='{provider ?? "(vazio)"}'): os evals medem a qualidade de um modelo real. " +
                       $"Configure {variable}={Required} e ANTHROPIC_API_KEY no .env.";
        }
        return null;
    }
}
