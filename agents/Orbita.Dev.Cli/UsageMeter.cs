using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Orbita.Dev.Cli;

/// <summary>Formata o `GET /v1/usage` como medidor de consumo. Os valores são os do Gateway; a CLI não recalcula o percentual.</summary>
public static class UsageMeter
{
    /// <summary>Espelho do limiar de aviso do Gateway (docs/decisoes-mva.md); o aviso oficial é o header x-orbita-budget-warning.</summary>
    public const int WarningPercent = 80;

    public static string Format(string usageJson)
    {
        try
        {
            return FormatCore(usageJson);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new ConnectionException("O Gateway devolveu o consumo em um formato inesperado.");
        }
    }

    private static string FormatCore(string usageJson)
    {
        using var doc = JsonDocument.Parse(usageJson);
        var root = doc.RootElement;
        var period = root.GetProperty("period");

        var sb = new StringBuilder();
        sb.Append("Consumo do mês (UTC, ").Append(Day(period, "start")).Append(" a ").Append(Day(period, "end")).Append("):\n");
        sb.Append(Line("Cota", root.GetProperty("quota"))).Append('\n');
        sb.Append(Line("Teto da equipe", root.GetProperty("team_cap")));
        return sb.ToString();
    }

    private static string Day(JsonElement period, string name)
    {
        var raw = period.GetProperty(name).GetString() ?? "";
        return raw.Length >= 10 ? raw[..10] : raw;
    }

    private static string Line(string label, JsonElement e)
    {
        var percent = e.GetProperty("percent").GetInt32();
        var line = string.Create(CultureInfo.InvariantCulture,
            $"  {label,-15} gasto US$ {e.GetProperty("spent_usd").GetDecimal():0.0000} | reservado US$ {e.GetProperty("reserved_usd").GetDecimal():0.0000} | limite US$ {e.GetProperty("limit_usd").GetDecimal():0.00} | {percent}%");
        return percent >= WarningPercent ? line + $"  << ATENÇÃO: perto do limite (a partir de {WarningPercent}%)" : line;
    }
}
