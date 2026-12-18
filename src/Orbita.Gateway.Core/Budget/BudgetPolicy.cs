using Orbita.Gateway.Core.Catalog;

namespace Orbita.Gateway.Core.Budget;

public enum BudgetLimit { Quota, TeamCap }

/// <summary>Nome estável (header, auditoria e corpo do erro) e mensagem de cada limite do orçamento: um só lugar conhece o enum.</summary>
public static class BudgetLimitNames
{
    public static string Of(BudgetLimit limit) => limit == BudgetLimit.Quota ? "quota" : "team_cap";

    public static string Message(BudgetLimit limit) =>
        limit == BudgetLimit.Quota ? "A Cota mensal do usuário foi esgotada." : "O Teto mensal da equipe foi esgotado.";
}

/// <summary>Gasto liquidado e Reservas vigentes de um limite no mês, com o próprio limite (USD).</summary>
public sealed record LimitUsage(decimal Spent, decimal Reserved, decimal Limit)
{
    public decimal Committed => Spent + Reserved;
    public int Percent => Limit <= 0 ? 0 : (int)Math.Floor(Committed / Limit * 100m);
}

public sealed record BudgetWarning(BudgetLimit Limit, int Percent)
{
    public string HeaderValue => $"{BudgetLimitNames.Of(Limit)}={Percent}";
}

public sealed record BudgetEvaluation(BudgetLimit? BlockedBy, BudgetWarning? Warning);

/// <summary>Regras puras do aviso e do bloqueio. Não conhecem banco nem flag além do booleano recebido.</summary>
public static class BudgetPolicy
{
    /// <summary>
    /// Avalia a Reserva de <paramref name="amount"/> contra a Cota e o Teto. O comprometido conta a própria Reserva.
    /// Estourar é passar de <c>BlockPercent</c>; exatamente no limite cabe. Com os dois estourados, cita o Teto da equipe.
    /// </summary>
    public static BudgetEvaluation Evaluate(LimitUsage quota, LimitUsage team, decimal amount, BudgetOptions options, bool blocking)
    {
        var q = quota with { Reserved = quota.Reserved + amount };
        var t = team with { Reserved = team.Reserved + amount };

        bool Exceeds(LimitUsage u) => u.Committed * 100m > u.Limit * options.BlockPercent;
        BudgetLimit? exceeded = null;
        if (Exceeds(t)) exceeded = BudgetLimit.TeamCap;
        else if (Exceeds(q)) exceeded = BudgetLimit.Quota;
        if (exceeded is not null && blocking) return new BudgetEvaluation(exceeded, null);

        var (limit, percent) = t.Percent >= q.Percent ? (BudgetLimit.TeamCap, t.Percent) : (BudgetLimit.Quota, q.Percent);
        var warning = percent >= options.WarnPercent ? new BudgetWarning(limit, percent) : null;
        return new BudgetEvaluation(null, warning);
    }
}

public static class ReservationCalculator
{
    /// <summary>Entrada estimada × preço de entrada + <c>max_tokens</c> × preço de saída, pelos preços do Catálogo.</summary>
    public static decimal Amount(ModelDefinition model, int estimatedInputTokens, int maxOutputTokens) =>
        estimatedInputTokens * model.InputPricePerMTok / 1_000_000m + maxOutputTokens * model.OutputPricePerMTok / 1_000_000m;
}

public static class BudgetPeriod
{
    public static DateTimeOffset Start(DateTimeOffset utcNow) => new(utcNow.Year, utcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
    public static DateTimeOffset End(DateTimeOffset utcNow) => Start(utcNow).AddMonths(1);
}
