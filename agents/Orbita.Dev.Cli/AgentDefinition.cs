namespace Orbita.Dev.Cli;

/// <summary>
/// Agente definido por um arquivo simples (ADR-003): cabeçalho `chave: valor` (name, model, max_tokens), uma linha `---` e as instruções.
/// Sem registro, catálogo nem governança: isso é a Fase 3.
/// </summary>
public sealed record AgentDefinition(string Name, string Model, int MaxTokens, string Instructions)
{
    public const int DefaultMaxTokens = 2000;
    private static readonly string[] Keys = ["name", "model", "max_tokens"];

    /// <summary>O agente padrão viaja ao lado do executável (ver o csproj).</summary>
    public static string DefaultPath() => Path.Combine(AppContext.BaseDirectory, "definitions", "code-review.md");

    public static AgentDefinition Load(string path)
    {
        if (!File.Exists(path)) throw new InputException($"Arquivo do agente não encontrado: {path}");
        return Parse(File.ReadAllText(path), path);
    }

    public static AgentDefinition Parse(string text, string file)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var (fields, separator) = ParseHeader(lines, file);

        var instructions = separator < 0 ? "" : string.Join('\n', lines.Skip(separator + 1)).Trim();
        if (instructions.Length == 0) throw new InputException($"{file}: o agente não tem instruções (escreva o texto depois da linha '---').");
        if (!fields.TryGetValue("model", out var model) || model.Length == 0) throw new InputException($"{file}: falta o campo 'model' (o Alias de modelo do agente).");

        var maxTokens = DefaultMaxTokens;
        if (fields.TryGetValue("max_tokens", out var raw) && (!int.TryParse(raw, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out maxTokens) || maxTokens <= 0))
            throw new InputException($"{file}: 'max_tokens' deve ser um inteiro positivo (recebido '{raw}').");

        return new AgentDefinition(fields.GetValueOrDefault("name", Path.GetFileNameWithoutExtension(file)), model, maxTokens, instructions);
    }

    /// <summary>Lê o cabeçalho `chave: valor` até a linha `---`; devolve os campos e o índice do separador (-1 se não houver).</summary>
    private static (Dictionary<string, string> Fields, int Separator) ParseHeader(string[] lines, string file)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line == "---") return (fields, i);
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var colon = line.IndexOf(':');
            if (colon <= 0) throw new InputException($"{file}: linha inválida no cabeçalho do agente (esperado 'chave: valor'): '{line}'.");
            var key = line[..colon].Trim();
            if (!Keys.Contains(key)) throw new InputException($"{file}: campo desconhecido '{key}'. Campos aceitos: {string.Join(", ", Keys)}.");
            if (!fields.TryAdd(key, line[(colon + 1)..].Trim())) throw new InputException($"{file}: campo '{key}' repetido.");
        }
        return (fields, -1);
    }
}
