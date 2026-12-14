using System.Text;

namespace Orbita.Dev.Cli;

/// <summary>Monta a mensagem do pedido: o diff e, depois, cada arquivo de contexto com o seu caminho. As instruções vão em `system`.</summary>
public static class ReviewPrompt
{
    public const string DiffMarker = "=== DIFF ===";

    public static string Build(string diff, IReadOnlyList<ContextFile> context)
    {
        var sb = new StringBuilder();
        sb.Append(DiffMarker).Append('\n').Append(diff.TrimEnd()).Append('\n');
        foreach (var file in context)
            sb.Append("\n=== ARQUIVO: ").Append(file.Path).Append(" ===\n").Append(file.Text.TrimEnd()).Append('\n');
        return sb.ToString();
    }

    public static string Summary(IReadOnlyList<ContextFile> context)
    {
        if (context.Count == 0) return "Sem arquivos de contexto.";
        var noun = context.Count == 1 ? "arquivo" : "arquivos";
        return $"{context.Count} {noun} de contexto, {context.Sum(f => f.Text.Length)} caracteres.";
    }
}
