using System.Text.RegularExpressions;

namespace Orbita.Gateway.Core.Masking;

/// <summary>Tipos de ocorrência mascarada. O nome é o que vai para a contagem da auditoria e do log.</summary>
public static class MaskTypes
{
    public const string Cpf = "cpf";
    public const string Email = "email";
    public const string AwsKey = "aws_key";
    public const string ApiKey = "api_key";
    public const string PrivateKey = "private_key";
    public const string Password = "password";

    public static readonly IReadOnlyList<string> All = [Cpf, Email, AwsKey, ApiKey, PrivateKey, Password];

    internal static string Prefix(string type) => type.ToUpperInvariant();
}

/// <summary>
/// Mapa de tokens de <b>um</b> Pedido. Vive só no <c>RequestContext</c> (memória do Pedido): nunca é estático, nunca vai
/// para banco, log nem auditoria. O mesmo valor repetido reaproveita o token; a contagem é por aparição.
/// </summary>
public sealed class MaskSession
{
    private readonly Dictionary<(string Type, string Value), string> _tokens = new();
    private readonly Dictionary<string, string> _values = new();
    private readonly Dictionary<string, int> _next = new();
    private readonly Dictionary<string, int> _counts = new();

    /// <summary>Contagem de aparições por tipo (só tipos que apareceram).</summary>
    public IReadOnlyDictionary<string, int> Counts => _counts;

    public bool HasEntries => _tokens.Count > 0;

    /// <summary>Devolve o token do valor, criando-o na primeira vez, e conta a aparição.</summary>
    public string Tokenize(string type, string value)
    {
        _counts[type] = _counts.GetValueOrDefault(type) + 1;
        if (_tokens.TryGetValue((type, value), out var existing)) return existing;
        var n = _next.GetValueOrDefault(type) + 1;
        _next[type] = n;
        var token = $"[{MaskTypes.Prefix(type)}_{n}]";
        _tokens[(type, value)] = token;
        _values[token] = value;
        return token;
    }

    /// <summary>
    /// Troca os tokens do mapa pelos valores originais numa só passada (nunca <c>Replace</c> em sequência:
    /// <c>[CPF_1]</c> é prefixo de <c>[CPF_10]</c>). Token fora do mapa fica como veio.
    /// </summary>
    public string Restore(string text)
    {
        if (_values.Count == 0 || text.Length == 0) return text;
        return TokenRx.Replace(text, m => _values.TryGetValue(m.Value, out var original) ? original : m.Value);
    }

    public static bool IsToken(string text) => WholeTokenRx.IsMatch(text);

    private static readonly Regex TokenRx = new(@"\[[A-Z_]+_\d+\]", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromSeconds(5));
    private static readonly Regex WholeTokenRx = new(@"^\[[A-Z_]+_\d+\]$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromSeconds(5));
}
