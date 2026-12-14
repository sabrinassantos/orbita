using System.Text.RegularExpressions;

namespace Orbita.Evals;

/// <summary>
/// Verificações exatas de um caso, feitas pelo runner na resposta do modelo. Existem porque o juiz também passa pelo Gateway, que
/// mascara CPF e e-mail antes do modelo: o juiz só vê marcadores e não consegue conferir a reidentificação.
/// </summary>
public static class ExactChecks
{
    /// <summary>Devolve o motivo da falha (sem citar valores nem a resposta), ou <c>null</c> se todas passaram.</summary>
    public static string? Failure(EvalCase c, string answer)
    {
        var missing = (c.MustContain ?? []).Count(v => !answer.Contains(v, StringComparison.Ordinal));
        if (missing > 0) return $"{missing} valor(es) esperado(s) ausente(s) na resposta";

        int matched;
        try
        {
            matched = (c.MustNotMatch ?? []).Count(p => Regex.IsMatch(answer, p, RegexOptions.None, TimeSpan.FromSeconds(1)));
        }
        catch (RegexMatchTimeoutException)
        {
            return "a verificação de padrão proibido excedeu o tempo limite";
        }
        if (matched > 0) return $"{matched} padrão(ões) proibido(s) presente(s) na resposta";

        return null;
    }
}
