using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Telemetry;

namespace Orbita.Gateway.Core.Audit;

/// <summary>
/// Fecha o Pedido uma única vez, no desfecho: sucesso liquida a Reserva, erro a libera, e sem Reserva só grava a linha; a linha de
/// auditoria vai junto, na mesma transação (ADR-004). Se a gravação falhar, a regra depende de o Provedor ter sido chamado
/// (<see cref="AuditOutcome.Policy"/>): bloqueado falha fechado (<c>503</c>); os demais tentam mais uma vez e, persistindo,
/// seguem com o desfecho original e registram a contingência.
/// </summary>
public sealed class RequestCloser(IBudgetLedger ledger, TimeProvider time, AuditOptions options, IAuditContingencyReporter contingency)
{
    /// <summary>Devolve o erro a responder: o original, ou <c>audit_unavailable</c> no Pedido bloqueado cuja linha não gravou.</summary>
    public async Task<CanonicalError?> CloseAsync(RequestContext context, CanonicalError? error)
    {
        using var span = OrbitaTelemetry.Source.StartActivity(TelemetrySpans.Close, System.Diagnostics.ActivityKind.Internal);
        span?.SetTag(TelemetrySpans.OutcomeTag, CloseOutcome(context, error));
        var record = context.ToAuditRecord(error, time.GetUtcNow());
        var attempts = AuditOutcome.Policy(error) == AuditFailurePolicy.FailClosed ? 1 : 2;
        Exception? failure = null;

        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                // O desfecho já aconteceu: o cliente desistir agora não pode impedir a gravação.
                await WriteAsync(context, error, record);
                return error;
            }
            catch (Exception ex)
            {
                failure = ex;
                span?.SetTag(TelemetrySpans.AuditFailureTag, ex.GetType().Name);
                if (attempt < attempts && options.RetryDelay > TimeSpan.Zero) await Task.Delay(options.RetryDelay, time);
            }
        }

        context.AuditNotRecorded = true;
        if (attempts == 1) return CanonicalError.AuditUnavailable();
        contingency.Report(record, failure!);
        return error;
    }

    private static string CloseOutcome(RequestContext context, CanonicalError? error)
    {
        if (context.Budget is null) return TelemetrySpans.OutcomeAuditOnly;
        return error is null && context.Cost is not null ? TelemetrySpans.OutcomeSettle : TelemetrySpans.OutcomeRelease;
    }

    private Task WriteAsync(RequestContext context, CanonicalError? error, AuditRecord record)
    {
        if (context.Budget?.Reservation is { } reservation)
            return error is null && context.Cost is { } cost
                ? ledger.SettleAsync(reservation, cost, record, CancellationToken.None)
                : ledger.ReleaseAsync(reservation, record, CancellationToken.None);
        return ledger.RecordAuditAsync(context.Caller.TenantId, record, CancellationToken.None);
    }
}
