using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Api.Anthropic;

namespace Orbita.Gateway.Api.Auth;

public sealed record DevTokenRequest(
    [property: JsonPropertyName("sub")] string? Sub,
    [property: JsonPropertyName("tenant_id")] string? TenantId,
    [property: JsonPropertyName("client_id")] string? ClientId);

public static class DevTokenEndpoint
{
    /// <summary>Emissor de teste: só em desenvolvimento. O token não leva dado pessoal, equipe nem Plano.</summary>
    public static void MapDevToken(this IEndpointRouteBuilder app)
    {
        app.MapPost("/dev/token", (DevTokenRequest body, AuthKeys keys, IOptions<AuthOptions> options, HttpContext http) =>
        {
            if (keys.DevKey is null) return Results.NotFound();
            if (string.IsNullOrWhiteSpace(body.Sub) || string.IsNullOrWhiteSpace(body.TenantId) || string.IsNullOrWhiteSpace(body.ClientId))
            {
                return AnthropicErrorWriter.ToResult(
                    CanonicalError.InvalidRequest("Informe sub, tenant_id e client_id."), RequestIdMiddleware.Get(http));
            }

            var o = options.Value;
            var now = DateTime.UtcNow;
            var descriptor = new SecurityTokenDescriptor
            {
                Issuer = o.Issuer,
                Audience = o.Audience,
                IssuedAt = now,
                NotBefore = now,
                Expires = now.AddHours(o.DevSigning.TokenLifetimeHours),
                Subject = new ClaimsIdentity(
                [
                    new Claim("sub", body.Sub),
                    new Claim(o.TenantClaim, body.TenantId),
                    new Claim("azp", body.ClientId),
                    new Claim("jti", Guid.NewGuid().ToString()),
                ]),
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(keys.DevKey.Rsa), SecurityAlgorithms.RsaSha256),
            };

            return Results.Json(new
            {
                access_token = new JsonWebTokenHandler().CreateToken(descriptor),
                token_type = "Bearer",
                expires_in = o.DevSigning.TokenLifetimeHours * 3600,
            });
        });
    }
}
