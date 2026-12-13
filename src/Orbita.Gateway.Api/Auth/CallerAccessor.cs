using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Api.Auth;

public static class CallerAccessor
{
    /// <summary>
    /// Monta o <see cref="Caller"/> só a partir do token validado: tenant e <c>sub</c> dos claims, Frente pelo <c>azp</c>.
    /// Nunca lê header, query ou corpo. Devolve <c>null</c> se faltar tenant ou <c>sub</c>.
    /// </summary>
    public static Caller? FromClaims(System.Security.Claims.ClaimsPrincipal user, AuthOptions options)
    {
        var tenant = user.FindFirst(options.TenantClaim)?.Value;
        var sub = user.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(tenant) || string.IsNullOrWhiteSpace(sub)) return null;

        var azp = user.FindFirst("azp")?.Value;
        string? frente = azp is not null && options.FrontByAzp.TryGetValue(azp, out var f) ? f : null;
        return new Caller(tenant, sub, frente);
    }
}
