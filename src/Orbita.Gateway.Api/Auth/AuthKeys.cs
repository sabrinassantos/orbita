using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Orbita.Gateway.Api.Auth;

/// <summary>
/// Resolve, uma vez, como o token é validado: <c>Authority</c> (descoberta OIDC), chave pública configurada ou,
/// só em <c>Development</c>, a chave de desenvolvimento. Fora de <c>Development</c>, sem Authority nem chave pública
/// a inicialização falha.
/// </summary>
public sealed class AuthKeys
{
    public SecurityKey? ValidationKey { get; }
    public DevKey? DevKey { get; }
    public bool UsesAuthority { get; }

    public AuthKeys(IOptions<AuthOptions> options, IHostEnvironment env)
    {
        var o = options.Value;
        UsesAuthority = !string.IsNullOrWhiteSpace(o.Authority);

        if (env.IsDevelopment()) DevKey = DevKey.LoadOrCreate(o.DevSigning.PrivateKeyPath);

        if (UsesAuthority) return;

        if (!string.IsNullOrWhiteSpace(o.PublicKeyPem))
        {
            var rsa = RSA.Create();
            rsa.ImportFromPem(o.PublicKeyPem);
            ValidationKey = new RsaSecurityKey(rsa);
        }
        else if (DevKey is not null)
        {
            ValidationKey = new RsaSecurityKey(DevKey.Rsa.ExportParameters(false));
        }
        else
        {
            throw new InvalidOperationException(
                "Autenticação não configurada: defina Auth:Authority ou Auth:PublicKeyPem (a chave de dev só existe em Development).");
        }
    }
}
