using Orbita.Gateway.Core.Routing;

namespace Orbita.Gateway.Api.Anthropic;

/// <summary>Única função de borda que escreve a Rota nos headers da resposta. O núcleo não conhece headers.</summary>
public static class RouteHeaders
{
    public const string Alias = "x-orbita-route-alias";
    public const string Reason = "x-orbita-route-reason";
    public const string Warning = "x-orbita-route-warning";

    public static void Write(HttpContext http, RouteDecision route)
    {
        http.Response.Headers[Alias] = route.Alias;
        http.Response.Headers[Reason] = route.Reason;
        if (route.Warning is not null) http.Response.Headers[Warning] = route.Warning;
    }
}
