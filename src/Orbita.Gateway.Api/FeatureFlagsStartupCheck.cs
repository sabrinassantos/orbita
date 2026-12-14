namespace Orbita.Gateway.Api;

/// <summary>Falha cedo: flag ausente ou inválida impede o Gateway de subir. Separado do <c>StartupValidation</c> para
/// que cada área (autenticação, Catálogo, Rota, flags) mude por um motivo só.</summary>
internal sealed class FeatureFlagsStartupCheck(IConfiguration config, ILoggerFactory loggers) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var flags = FeatureFlagsValidator.Validate(config);
        if (!flags.IsValid)
            throw new InvalidOperationException(
                $"Feature flags inválidas na seção {FeatureFlagsValidator.Section}: " + string.Join(" | ", flags.Problems));

        var log = loggers.CreateLogger("Orbita.Gateway.Features");
        if (log.IsEnabled(LogLevel.Information)) log.LogInformation("Feature flags: {Flags}", string.Join(", ", flags.Entries));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
