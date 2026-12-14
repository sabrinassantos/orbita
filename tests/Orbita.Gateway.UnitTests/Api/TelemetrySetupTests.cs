using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Orbita.Gateway.Api;

namespace Orbita.Gateway.UnitTests.Api;

/// <summary>Só monta o builder e o provedor (nada sobe): confere o nome do serviço e quando o exportador OTLP é registrado.</summary>
public class TelemetrySetupTests
{
    private static WebApplicationBuilder Builder(params (string Key, string Value)[] config)
    {
        var builder = WebApplication.CreateBuilder();
        // Só o que o teste define vale: variáveis de ambiente da máquina não podem mudar o resultado.
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OTEL_SERVICE_NAME"] = null, ["OTEL_EXPORTER_OTLP_ENDPOINT"] = null,
        });
        builder.Configuration.AddInMemoryCollection(config.ToDictionary(c => c.Key, c => (string?)c.Value));
        return builder.AddOrbitaTelemetry();
    }

    private static string? ServiceName(WebApplicationBuilder builder)
    {
        using var app = builder.Build();
        var resource = app.Services.GetRequiredService<TracerProvider>().GetResource();
        return resource.Attributes.FirstOrDefault(a => a.Key == "service.name").Value as string;
    }

    private static bool HasOtlpExporter(WebApplicationBuilder builder) =>
        builder.Services.Any(d => (d.ServiceType.FullName ?? "").Contains("Otlp", StringComparison.Ordinal)
                                  || (d.ImplementationType?.FullName ?? "").Contains("Otlp", StringComparison.Ordinal));

    [Fact]
    public void The_service_name_defaults_to_orbita_gateway() =>
        Assert.Equal("orbita-gateway", ServiceName(Builder()));

    [Fact]
    public void OTEL_SERVICE_NAME_overrides_the_service_name() =>
        Assert.Equal("orbita-gateway-teste", ServiceName(Builder(("OTEL_SERVICE_NAME", "orbita-gateway-teste"))));

    [Fact]
    public void Without_an_endpoint_no_otlp_exporter_is_registered() =>
        Assert.False(HasOtlpExporter(Builder()));

    [Fact]
    public void A_blank_endpoint_is_the_same_as_none() =>
        Assert.False(HasOtlpExporter(Builder(("OTEL_EXPORTER_OTLP_ENDPOINT", "  "))));

    [Fact]
    public void With_an_endpoint_the_otlp_exporter_is_registered() =>
        Assert.True(HasOtlpExporter(Builder(("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:4317"))));
}
