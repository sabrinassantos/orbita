using System.Diagnostics;
using System.Text;

namespace Orbita.Dev.Cli;

public sealed record GitResult(int ExitCode, string Output, string Error);

public interface IGit
{
    Task<GitResult> DiffAsync(string repo, string reference, CancellationToken ct = default);
}

/// <summary>Roda `git -C &lt;repo&gt; diff --no-color &lt;ref&gt; --` com lista de argumentos (a referência nunca vira texto de linha de comando).</summary>
public sealed class ProcessGit : IGit
{
    public async Task<GitResult> DiffAsync(string repo, string reference, CancellationToken ct = default)
    {
#pragma warning disable S4036 // O git vem do PATH de propósito: o caminho muda entre Windows, Linux e a imagem Docker.
        var psi = new ProcessStartInfo("git")
#pragma warning restore S4036
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        // A detecção de "fora de um repositório" lê a mensagem do git: fixa o idioma.
        psi.Environment["LC_ALL"] = "C";
        foreach (var a in new[] { "-C", repo, "diff", "--no-color", reference, "--" }) psi.ArgumentList.Add(a);

        try
        {
            using var process = Process.Start(psi) ?? throw new ConnectionException("Não consegui iniciar o git.");
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            return new GitResult(process.ExitCode, await output, await error);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new InputException("O git não foi encontrado no PATH. Instale o git para usar o comando review.");
        }
    }
}
