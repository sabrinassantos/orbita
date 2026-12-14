using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Emissor de teste com <c>iss</c>, <c>aud</c> e chave próprios. Dois deles provam a troca de emissor por configuração.</summary>
public sealed class TestIssuer(string issuer, string audience)
{
    public const string AnaSub = "a0000000-0000-4000-8000-000000000001";
    public const string BrunoSub = "b0000000-0000-4000-8000-000000000002";
    public const string EvalsSub = "e0000000-0000-4000-8000-000000000003";

    private readonly RSA _rsa = RSA.Create(2048);
    public string Issuer { get; } = issuer;
    public string Audience { get; } = audience;
    public string PublicKeyPem => _rsa.ExportSubjectPublicKeyInfoPem();

    public static TestIssuer Orbita() => new("orbita-dev", "orbita-gateway");
    public static TestIssuer Keycloak() => new("https://keycloak.example.com/realms/orbita", "orbita-gateway-kc");

    public string Token(
        string sub, string? tenant, string? azp = "orbita-dev",
        DateTime? notBefore = null, DateTime? expires = null,
        string? issuer = null, string? audience = null,
        string algorithm = SecurityAlgorithms.RsaSha256, SecurityKey? signWith = null)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim> { new("sub", sub), new("jti", Guid.NewGuid().ToString()) };
        if (tenant is not null) claims.Add(new Claim("tenant_id", tenant));
        if (azp is not null) claims.Add(new Claim("azp", azp));

        var key = signWith ?? new RsaSecurityKey(_rsa);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer ?? Issuer,
            Audience = audience ?? Audience,
            IssuedAt = now,
            NotBefore = notBefore ?? now.AddMinutes(-1),
            Expires = expires ?? now.AddHours(1),
            Subject = new ClaimsIdentity(claims),
            SigningCredentials = new SigningCredentials(key, algorithm),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    public string Ana(string azp = "orbita-dev") => Token(AnaSub, "vertice", azp);
    public string Bruno(string azp = "orbita-dev") => Token(BrunoSub, "acme", azp);
    public string Evals(string azp = "orbita-evals") => Token(EvalsSub, "vertice", azp);
}
