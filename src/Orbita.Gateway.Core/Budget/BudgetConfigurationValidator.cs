namespace Orbita.Gateway.Core.Budget;

public static class BudgetConfigurationValidator
{
    /// <summary>Erros de configuração; vazio quando válida. Cada mensagem cita o nome das opções.</summary>
    public static IReadOnlyList<string> Validate(BudgetOptions budget, LimitsOptions limits, ResilienceOptions resilience)
    {
        var errors = new List<string>();
        ValidateBudget(budget, errors);
        ValidateLimits(limits, errors);
        ValidateResilience(resilience, errors);
        ValidateReservationTtl(budget, resilience, errors);
        return errors;
    }

    private static void ValidateBudget(BudgetOptions budget, List<string> errors)
    {
        if (budget.WarnPercent < 1) errors.Add("Orbita:Budget:WarnPercent deve ser maior ou igual a 1.");
        if (budget.BlockPercent < 1) errors.Add("Orbita:Budget:BlockPercent deve ser maior ou igual a 1.");
        if (budget.WarnPercent >= budget.BlockPercent) errors.Add("Orbita:Budget:WarnPercent deve ser menor que Orbita:Budget:BlockPercent.");
        if (budget.ReservationTtl <= TimeSpan.Zero) errors.Add("Orbita:Budget:ReservationTtl deve ser maior que zero.");
        if (budget.TtlMargin < TimeSpan.Zero) errors.Add("Orbita:Budget:TtlMargin não pode ser negativo.");
    }

    private static void ValidateLimits(LimitsOptions limits, List<string> errors)
    {
        if (limits.RateWindow <= TimeSpan.Zero) errors.Add("Orbita:Limits:RateWindow deve ser maior que zero.");
        if (limits.RequestsPerWindow < 1) errors.Add("Orbita:Limits:RequestsPerWindow deve ser maior ou igual a 1.");
        if (limits.MaxConcurrent < 1) errors.Add("Orbita:Limits:MaxConcurrent deve ser maior ou igual a 1.");
    }

    private static void ValidateResilience(ResilienceOptions resilience, List<string> errors)
    {
        if (resilience.ProviderTimeout <= TimeSpan.Zero) errors.Add("Orbita:Resilience:ProviderTimeout deve ser maior que zero.");
        if (resilience.MaxRetries is < 0 or > 1) errors.Add("Orbita:Resilience:MaxRetries deve ser 0 ou 1.");
        if (resilience.BackoffBase < TimeSpan.Zero) errors.Add("Orbita:Resilience:BackoffBase não pode ser negativo.");
        if (resilience.RetryAfterCap < TimeSpan.Zero) errors.Add("Orbita:Resilience:RetryAfterCap não pode ser negativo.");
    }

    private static void ValidateReservationTtl(BudgetOptions budget, ResilienceOptions resilience, List<string> errors)
    {
        // A Reserva não pode vencer no meio da chamada (senão outro pedido gastaria o mesmo saldo).
        if (resilience is { ProviderTimeout.Ticks: > 0, MaxRetries: >= 0 and <= 1 } && resilience.RetryAfterCap >= TimeSpan.Zero && budget.TtlMargin >= TimeSpan.Zero)
        {
            var worstCase = (resilience.MaxRetries + 1) * resilience.ProviderTimeout + resilience.RetryAfterCap + budget.TtlMargin;
            if (budget.ReservationTtl <= worstCase)
                errors.Add($"Orbita:Budget:ReservationTtl ({budget.ReservationTtl}) deve ser maior que (MaxRetries + 1) × Orbita:Resilience:ProviderTimeout + RetryAfterCap + Orbita:Budget:TtlMargin ({worstCase}).");
        }
    }
}
