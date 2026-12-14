using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.UnitTests.Core;

internal sealed class NullContingency : IAuditContingencyReporter
{
    public void Report(AuditRecord record, Exception failure) { }
}

internal static class TestPipelines
{
    /// <summary>Pipeline com o fechamento real sobre o ledger de teste, sem pausa entre as tentativas da auditoria.</summary>
    public static MessagePipeline Create(IEnumerable<IPipelineStep> steps, IBudgetLedger ledger, IAuditContingencyReporter? reporter = null)
    {
        var time = TimeProvider.System;
        var closer = new RequestCloser(ledger, time, new AuditOptions { RetryDelay = TimeSpan.Zero }, reporter ?? new NullContingency());
        return new MessagePipeline(steps, closer, time);
    }
}
