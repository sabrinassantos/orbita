using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Faz o insert em <c>audit_log</c> lançar exceção, para provar a falha fechada, a segunda tentativa e a atomicidade.</summary>
public sealed class AuditFailureInterceptor : DbCommandInterceptor
{
    private int _failures;
    private long _attempts;

    /// <summary>Quantos inserts em <c>audit_log</c> ainda falham. <c>int.MaxValue</c> = todos.</summary>
    public int Failures { get => Volatile.Read(ref _failures); set => Volatile.Write(ref _failures, value); }

    /// <summary>Quantas vezes o Gateway tentou inserir em <c>audit_log</c> (com ou sem falha).</summary>
    public long Attempts => Interlocked.Read(ref _attempts);

    public void Reset() { Failures = 0; Interlocked.Exchange(ref _attempts, 0); }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("INSERT INTO audit_log", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _attempts);
            if (Failures > 0)
            {
                if (Failures != int.MaxValue) Interlocked.Decrement(ref _failures);
                throw new InvalidOperationException("auditoria fora (falha injetada pelo teste)");
            }
        }
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}
