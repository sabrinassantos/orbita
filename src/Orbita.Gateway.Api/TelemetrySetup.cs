using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Orbita.Gateway.Core.Telemetry;

namespace Orbita.Gateway.Api;

/// <summary>
/// Liga o SDK do OpenTelemetry à telemetria do <c>Core</c>. O destino vem de <c>OTEL_EXPORTER_OTLP_ENDPOINT</c>: sem ela, nenhum
/// exportador é registrado (testes e execução sem painel não tentam conexão). Sem instrumentação do HTTP do Provedor nem do Npgsql
/// e sem captura de corpo ou de headers: o conteúdo nunca entra em trace, métrica ou log.
/// </summary>
public static class TelemetrySetup
{
    public const string DefaultServiceName = "orbita-gateway";

    public static WebApplicationBuilder AddOrbitaTelemetry(this WebApplicationBuilder builder)
    {
        var serviceName = builder.Configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } n ? n : DefaultServiceName;

        var otel = builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            .WithTracing(t => t.AddSource(OrbitaTelemetry.Name).AddAspNetCoreInstrumentation(o => o.RecordException = false))
            .WithMetrics(m => m.AddMeter(OrbitaTelemetry.Name))
            .WithLogging(null, o =>
            {
                o.IncludeFormattedMessage = true;
                o.IncludeScopes = false;
            });

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"])) otel.UseOtlpExporter();
        return builder;
    }
}
