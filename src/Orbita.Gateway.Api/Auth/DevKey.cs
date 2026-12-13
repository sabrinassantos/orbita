using System.Security.Cryptography;

namespace Orbita.Gateway.Api.Auth;

/// <summary>
/// Chave RSA de desenvolvimento, lida de <see cref="DevSigningOptions.PrivateKeyPath"/>; gerada na primeira subida
/// se o arquivo não existir. Só é usada em <c>Development</c>.
/// </summary>
public sealed class DevKey
{
    public RSA Rsa { get; }

    private DevKey(RSA rsa) => Rsa = rsa;

    public static DevKey LoadOrCreate(string path)
    {
        var rsa = RSA.Create(2048);
        if (File.Exists(path))
        {
            rsa.ImportFromPem(File.ReadAllText(path));
        }
        else
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, rsa.ExportPkcs8PrivateKeyPem());
        }
        return new DevKey(rsa);
    }
}
