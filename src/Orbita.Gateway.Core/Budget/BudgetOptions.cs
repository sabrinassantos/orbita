namespace Orbita.Gateway.Core.Budget;

/// <summary>Orçamento (<c>Orbita:Budget</c>). Os percentuais são hipóteses nossas, não do desafio.</summary>
public sealed class BudgetOptions
{
    public const string Section = "Orbita:Budget";

    /// <summary>A partir deste percentual do limite mais próximo, a resposta segue com <c>x-orbita-budget-warning</c>.</summary>
    public int WarnPercent { get; set; } = 80;

    /// <summary>Reserva que faria o gasto passar deste percentual é bloqueada (com <c>BudgetBlocking</c> ligada).</summary>
    public int BlockPercent { get; set; } = 100;

    /// <summary>Validade da Reserva. Vencida, é ignorada no saldo (sem rotina em segundo plano).</summary>
    public TimeSpan ReservationTtl { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Folga entre o fim máximo da chamada ao Provedor e o vencimento da Reserva.</summary>
    public TimeSpan TtlMargin { get; set; } = TimeSpan.FromSeconds(30);
}

/// <summary>Limites de vazão por Usuário (<c>Orbita:Limits</c>), iguais para todos.</summary>
public sealed class LimitsOptions
{
    public const string Section = "Orbita:Limits";

    public TimeSpan RateWindow { get; set; } = TimeSpan.FromSeconds(60);
    public int RequestsPerWindow { get; set; } = 30;
    public int MaxConcurrent { get; set; } = 5;
}

/// <summary>Resiliência frente ao Provedor (<c>Orbita:Resilience</c>).</summary>
public sealed class ResilienceOptions
{
    public const string Section = "Orbita:Resilience";

    public TimeSpan ProviderTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>0 ou 1. Circuit breaker e mais retries ficam para a Fase 3.</summary>
    public int MaxRetries { get; set; } = 1;
    public TimeSpan BackoffBase { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Teto da espera do retry, inclusive quando o Provedor pede mais com <c>retry-after</c>.</summary>
    public TimeSpan RetryAfterCap { get; set; } = TimeSpan.FromSeconds(5);
}

public static class BudgetConfigurationValidator
{
    /// <summary>Erros de configuração; vazio quando válida. Cada mensagem cita o nome das opções.</summary>
    public static IReadOnlyList<string> Validate(BudgetOptions budget, LimitsOptions limits, ResilienceOptions resilience)
    {
        var errors = new List<string>();
        if (budget.WarnPercent < 1) errors.Add("Orbita:Budget:WarnPercent deve ser maior ou igual a 1.");
        if (budget.BlockPercent < 1) errors.Add("Orbita:Budget:BlockPercent deve ser maior ou igual a 1.");
        if (budget.WarnPercent >= budget.BlockPercent) errors.Add("Orbita:Budget:WarnPercent deve ser menor que Orbita:Budget:BlockPercent.");
        if (budget.ReservationTtl <= TimeSpan.Zero) errors.Add("Orbita:Budget:ReservationTtl deve ser maior que zero.");
        if (budget.TtlMargin < TimeSpan.Zero) errors.Add("Orbita:Budget:TtlMargin não pode ser negativo.");

        if (limits.RateWindow <= TimeSpan.Zero) errors.Add("Orbita:Limits:RateWindow deve ser maior que zero.");
        if (limits.RequestsPerWindow < 1) errors.Add("Orbita:Limits:RequestsPerWindow deve ser maior ou igual a 1.");
        if (limits.MaxConcurrent < 1) errors.Add("Orbita:Limits:MaxConcurrent deve ser maior ou igual a 1.");

        if (resilience.ProviderTimeout <= TimeSpan.Zero) errors.Add("Orbita:Resilience:ProviderTimeout deve ser maior que zero.");
        if (resilience.MaxRetries is < 0 or > 1) errors.Add("Orbita:Resilience:MaxRetries deve ser 0 ou 1.");
        if (resilience.BackoffBase < TimeSpan.Zero) errors.Add("Orbita:Resilience:BackoffBase não pode ser negativo.");
        if (resilience.RetryAfterCap < TimeSpan.Zero) errors.Add("Orbita:Resilience:RetryAfterCap não pode ser negativo.");

        // A Reserva não pode vencer no meio da chamada (senão outro pedido gastaria o mesmo saldo).
        if (resilience is { ProviderTimeout.Ticks: > 0, MaxRetries: >= 0 and <= 1 } && resilience.RetryAfterCap >= TimeSpan.Zero && budget.TtlMargin >= TimeSpan.Zero)
        {
            var worstCase = (resilience.MaxRetries + 1) * resilience.ProviderTimeout + resilience.RetryAfterCap + budget.TtlMargin;
            if (budget.ReservationTtl <= worstCase)
                errors.Add($"Orbita:Budget:ReservationTtl ({budget.ReservationTtl}) deve ser maior que (MaxRetries + 1) × Orbita:Resilience:ProviderTimeout + RetryAfterCap + Orbita:Budget:TtlMargin ({worstCase}).");
        }
        return errors;
    }
}
