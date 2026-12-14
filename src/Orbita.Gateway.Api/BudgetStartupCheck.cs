using Orbita.Gateway.Core.Budget;

namespace Orbita.Gateway.Api;

/// <summary>Falha cedo: orçamento, limites de vazão e resiliência inválidos impedem o Gateway de subir.</summary>
internal sealed class BudgetStartupCheck(BudgetOptions budget, LimitsOptions limits, ResilienceOptions resilience) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var errors = BudgetConfigurationValidator.Validate(budget, limits, resilience);
        if (errors.Count > 0)
            throw new InvalidOperationException("Orçamento inválido: " + string.Join(" | ", errors));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
