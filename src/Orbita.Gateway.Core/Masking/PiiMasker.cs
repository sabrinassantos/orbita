using System.Text.RegularExpressions;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Masking;

/// <summary>
/// Detector puro de CPF, e-mail e segredos de código. Sem I/O, sem rede, sem modelo. Toda expressão regular é
/// <c>NonBacktracking</c> (tempo linear) e tem tempo máximo, para um texto hostil não travar o Gateway.
/// </summary>
public static class PiiMasker
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    /// <summary>
    /// Troca as ocorrências de <paramref name="text"/> por tokens da <paramref name="session"/>. Segredos primeiro (a chave
    /// privada contém linhas que o detector de e-mail ou de CPF não deve fatiar), depois e-mail e CPF.
    /// CPF e e-mail são sempre mascarados; os segredos só com <paramref name="secrets"/>.
    /// </summary>
    public static string Mask(string text, MaskSession session, bool secrets)
    {
        if (string.IsNullOrEmpty(text)) return text;
        try
        {
            if (secrets)
            {
                text = PrivateKeyBlockRx.Replace(text, m => session.Tokenize(MaskTypes.PrivateKey, m.Value));
                text = PrivateKeyOpenRx.Replace(text, m => session.Tokenize(MaskTypes.PrivateKey, m.Value));
                text = AwsKeyRx.Replace(text, m => session.Tokenize(MaskTypes.AwsKey, m.Value));
                text = ApiKeyRx.Replace(text, m => session.Tokenize(MaskTypes.ApiKey, m.Value));
                text = PasswordRx.Replace(text, m =>
                    MaskSession.IsToken(m.Groups[2].Value) ? m.Value : m.Groups[1].Value + session.Tokenize(MaskTypes.Password, m.Groups[2].Value));
            }
            text = EmailRx.Replace(text, m => session.Tokenize(MaskTypes.Email, m.Value));
            text = FormattedCpfRx.Replace(text, m => session.Tokenize(MaskTypes.Cpf, m.Value));
            // Só dígitos: exatamente 11 dígitos seguidos e verificadores válidos (11 dígitos soltos podem ser telefone ou outro código).
            text = DigitRunRx.Replace(text, m =>
                m.Length == 11 && CpfValidator.IsValid(m.ValueSpan) ? session.Tokenize(MaskTypes.Cpf, m.Value) : m.Value);
            return text;
        }
        catch (RegexMatchTimeoutException)
        {
            // Falha fechada: nunca deixa texto sem mascarar seguir para o Provedor.
            throw new CanonicalErrorException(CanonicalError.InvalidRequest("O texto é complexo demais para o Mascaramento."));
        }
    }

    private static Regex Build(string pattern, RegexOptions extra = RegexOptions.None) => new(pattern, Opts | extra, Timeout);

    private static readonly Regex PrivateKeyBlockRx = Build(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z ]*PRIVATE KEY-----");

    // Sem o END (texto truncado): mascara do BEGIN até o fim do bloco de texto, em vez de deixar a chave passar.
    private static readonly Regex PrivateKeyOpenRx = Build(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*");

    private static readonly Regex AwsKeyRx = Build(@"\bAKIA[0-9A-Z]{16}\b");

    private static readonly Regex ApiKeyRx = Build(@"\bsk-[A-Za-z0-9_\-]{20,}");

    // Mantém o nome do campo e mascara só o valor (até espaço, aspas, ';' ou '&').
    private static readonly Regex PasswordRx = Build(@"(password\s*=\s*)([^\s""';&]+)", RegexOptions.IgnoreCase);

    private static readonly Regex EmailRx = Build(@"[\p{L}\p{N}._%+\-]+@[\p{L}\p{N}\-]+(?:\.[\p{L}\p{N}\-]+)+");

    private static readonly Regex FormattedCpfRx = Build(@"\d{3}\.\d{3}\.\d{3}-\d{2}"); // sem fronteira: formatado é mascarado sempre, mesmo colado a letras ou dígitos

    private static readonly Regex DigitRunRx = Build(@"\d+");
}
