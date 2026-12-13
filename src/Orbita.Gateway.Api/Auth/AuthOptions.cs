namespace Orbita.Gateway.Api.Auth;

public sealed class AuthOptions
{
    public const string Section = "Auth";

    public string Issuer { get; set; } = "orbita-dev";
    public string Audience { get; set; } = "orbita-gateway";

    /// <summary>Chave pública RSA (PEM) usada para validar a assinatura. Alternativa a <see cref="Authority"/>.</summary>
    public string? PublicKeyPem { get; set; }

    /// <summary>Se configurada, a validação usa a descoberta OIDC desta autoridade (Keycloak, Fase 1).</summary>
    public string? Authority { get; set; }

    /// <summary>Nome do claim do tenant, mapeável por configuração.</summary>
    public string TenantClaim { get; set; } = "tenant_id";

    public int ClockSkewSeconds { get; set; } = 60;

    /// <summary>Tabela <c>azp</c> → Frente. Um <c>azp</c> fora da tabela é aceito com Frente nula.</summary>
    public Dictionary<string, string> FrontByAzp { get; set; } = new()
    {
        ["orbita-office"] = "Office",
        ["orbita-dev"] = "Dev",
    };

    public DevSigningOptions DevSigning { get; set; } = new();
}

public sealed class DevSigningOptions
{
    /// <summary>Arquivo da chave privada de desenvolvimento (volume do compose; nunca no repositório).</summary>
    public string PrivateKeyPath { get; set; } = ".dev-keys/dev-signing.pem";

    public int TokenLifetimeHours { get; set; } = 8;
}
