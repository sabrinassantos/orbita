using System.Diagnostics;
using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Telemetry;

namespace Orbita.Gateway.Core.Pipeline;

/// <summary>
/// Executa os passos na ordem registrada e entrega o desfecho ao <see cref="RequestCloser"/>, que fecha o Pedido num só lugar
/// (Liquidação ou liberação da Reserva mais a linha de auditoria). Cobre erro, exceção e cancelamento.
/// </summary>
public sealed class MessagePipeline(IEnumerable<IPipelineStep> steps, RequestCloser closer, TimeProvider time)
{
    private readonly IReadOnlyList<IPipelineStep> _steps = steps.ToList();

    public async Task<CanonicalError?> RunAsync(RequestContext context, CancellationToken cancellationToken = default)
    {
        context.ReceivedAt ??= time.GetUtcNow();
        using var activity = OrbitaTelemetry.Source.StartActivity(TelemetrySpans.Request, ActivityKind.Internal);
        CanonicalError? error = null;
        Exception? thrown = null;
        try
        {
            foreach (var step in _steps)
            {
                error = await step.ExecuteAsync(context, cancellationToken);
                if (error is not null) break;
            }
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            error = CanonicalError.ClientCancelled();
            thrown = ex;
        }
        catch (Exception ex)
        {
            error = CanonicalError.Internal();
            thrown = ex;
        }

        var final = await FinishAsync(context, error, activity);
        if (thrown is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(thrown).Throw();
        return final;
    }

    /// <summary>Audita o Pedido que falhou antes do pipeline (por exemplo, corpo malformado). Devolve o erro a responder.</summary>
    public async Task<CanonicalError> CloseFailedAsync(RequestContext context, CanonicalError error)
    {
        context.ReceivedAt ??= time.GetUtcNow();
        using var activity = OrbitaTelemetry.Source.StartActivity(TelemetrySpans.Request, ActivityKind.Internal);
        return (await FinishAsync(context, error, activity))!;
    }

    /// <summary>Fecha o Pedido e só então grava a telemetria, com o desfecho final (o fechamento pode trocar o erro por <c>audit_unavailable</c>).</summary>
    private async Task<CanonicalError?> FinishAsync(RequestContext context, CanonicalError? error, Activity? activity)
    {
        var final = await closer.CloseAsync(context, error);
        OrbitaTelemetry.RecordRequest(context, final, time.GetUtcNow() - context.ReceivedAt!.Value, activity);
        return final;
    }
}
