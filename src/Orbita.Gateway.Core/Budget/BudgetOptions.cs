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
