using System.Text;

namespace Orbita.Dev.Cli;

public sealed record ContextFile(string Path, string Text);

/// <summary>Arquivos de contexto: só texto UTF-8. Binário, diretório e arquivo inexistente são recusados antes de qualquer chamada ao Gateway.</summary>
public static class ContextFiles
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static IReadOnlyList<ContextFile> Read(IEnumerable<string> paths)
    {
        var files = new List<ContextFile>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path)) throw new InputException($"--context aceita arquivos, não pastas: {path}");
            if (!File.Exists(path)) throw new InputException($"Arquivo de contexto não encontrado: {path}");

            var bytes = File.ReadAllBytes(path);
            if (Array.IndexOf(bytes, (byte)0) >= 0) throw new InputException($"Arquivo de contexto binário (só texto é aceito): {path}");
            try
            {
                files.Add(new ContextFile(path, Strict.GetString(bytes)));
            }
            catch (DecoderFallbackException)
            {
                throw new InputException($"Arquivo de contexto não é texto UTF-8 válido: {path}");
            }
        }
        return files;
    }
}
