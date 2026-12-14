namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Aliases do seed (Ana no Plano básico, Bruno no premium): fonte única para os testes de lista de modelos e de seed.</summary>
public static class SeedAliases
{
    /// <summary>Aliases gravados no Plano (<c>plans.allowed_aliases</c>); o <c>orbita-auto</c> é do núcleo e não entra no Plano.</summary>
    public static readonly string[] BasicPlan = ["orbita-economico"];
    public static readonly string[] PremiumPlan = ["orbita-economico", "orbita-premium"];

    /// <summary>O que <c>GET /v1/models</c> lista: o <c>orbita-auto</c> mais os do Plano.</summary>
    public static readonly string[] BasicModels = ["orbita-auto", .. BasicPlan];
    public static readonly string[] PremiumModels = ["orbita-auto", .. PremiumPlan];
}
