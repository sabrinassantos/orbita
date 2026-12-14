using Orbita.Gateway.Core.Audit;

namespace Orbita.Gateway.Api;

/// <summary>Falha cedo: opções de auditoria inválidas impedem o Gateway de subir.</summary>
internal sealed class AuditStartupCheck(AuditOptions audit) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var errors = audit.Validate();
        if (errors.Count > 0)
            throw new InvalidOperationException("Auditoria inválida: " + string.Join(" | ", errors));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
