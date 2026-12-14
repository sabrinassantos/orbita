using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Features;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Core.Budget;

/// <summary>
/// Rate limit, pedidos simultâneos e orçamento, nessa ordem, numa só chamada ao ledger (uma transação).
/// Pedido barrado não cria Reserva e não chega ao Provedor.
/// </summary>
public sealed class ThrottleAndReserveStep(IBudgetLedger ledger, IFeatureFlags flags, BudgetOptions budget, LimitsOptions limits) : IPipelineStep
{
    public async Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var user = context.User!;
        var amount = ReservationCalculator.Amount(
            context.Model!, context.EstimatedInputTokens ?? 0, context.Request.Options.MaxOutputTokens ?? 0);
        var blocking = await flags.IsEnabledAsync(Feature.BudgetBlocking, cancellationToken);

        var result = await ledger.ReserveAsync(new ReserveRequest(
            context.Caller.TenantId, context.RequestId, user.Team.Id, user.Sub, amount,
            user.Plan.MonthlyQuotaUsd, user.Team.MonthlyCapUsd, blocking, budget, limits), cancellationToken);

        switch (result)
        {
            case ReserveResult.Denied denied:
                return denied.Error;
            case ReserveResult.Accepted accepted:
                context.Reservation = accepted.Reservation;
                context.ReservedUsd = amount;
                context.BudgetWarning = accepted.Warning;
                return null;
            default:
                throw new InvalidOperationException("Resultado de Reserva desconhecido.");
        }
    }
}

/// <summary>Troca a Reserva pelo custo real (calculado pelo núcleo). Se a gravação falhar, a Reserva vence sozinha.</summary>
public sealed class SettleStep(IBudgetLedger ledger) : IPipelineStep
{
    public async Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        if (context.Reservation is null || context.Cost is null) return null;

        // O Provedor já respondeu e foi pago: o cliente cancelar agora não pode impedir a Liquidação.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                await ledger.SettleAsync(context.Reservation, context.Cost.Value, CancellationToken.None);
                break;
            }
            catch (Exception) when (attempt == 0)
            {
                // Uma segunda tentativa; depois disso a resposta segue e a Reserva vence sozinha.
            }
            catch (Exception)
            {
                context.SettleFailed = true;
            }
        }
        // Liquidada ou não, o pipeline não deve liberar: a resposta paga é entregue.
        context.ReservationClosed = true;
        return null;
    }
}
