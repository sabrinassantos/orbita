namespace Orbita.Gateway.Core.Masking;

/// <summary>Validação dos dígitos verificadores do CPF (módulo 11).</summary>
public static class CpfValidator
{
    /// <summary>Verdadeiro se há 11 dígitos, não todos iguais, com os dois verificadores corretos. Aceita só dígitos.</summary>
    public static bool IsValid(ReadOnlySpan<char> digits)
    {
        if (digits.Length != 11) return false;
        var d = new int[11];
        for (var i = 0; i < 11; i++)
        {
            if (digits[i] is < '0' or > '9') return false;
            d[i] = digits[i] - '0';
        }
        if (d.Distinct().Count() == 1) return false;
        return d[9] == Check(d, 9) && d[10] == Check(d, 10);
    }

    private static int Check(int[] d, int length)
    {
        var sum = 0;
        for (var i = 0; i < length; i++) sum += d[i] * (length + 1 - i);
        var rest = sum * 10 % 11;
        return rest == 10 ? 0 : rest;
    }
}
