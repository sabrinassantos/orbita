using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orbita.Providers.Simulated;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Como o Catálogo de teste nomeia o provedor por trás dos aliases.</summary>
public enum CatalogKind { Default, SimulatedAsAnthropic, SimulatedAsOpenAi }

/// <summary>Sobe o Gateway real contra o Postgres do compose, com o Simulated e um emissor de teste.</summary>
public sealed class GatewayFactory(
    TestIssuer? issuer = null,
    CatalogKind catalog = CatalogKind.Default,
    string environment = "Development",
    bool omitAuthConfig = false,
    string? appConnectionString = null,
    Dictionary<string, string?>? extraConfig = null,
    string? devKeyDir = null,
    TimeProvider? timeProvider = null) : WebApplicationFactory<Program>
{
    public TestIssuer Issuer { get; } = issuer ?? TestIssuer.Orbita();
    public SimulatedOptions Simulated { get; } = new();
    private readonly string _devKeyDir = devKeyDir ?? Path.Combine(Path.GetTempPath(), "orbita-test-" + Guid.NewGuid().ToString("N"));
    private readonly bool _ownsDevKeyDir = devKeyDir is null;
    public CapturingLogProvider Logs { get; } = new();

    /// <summary>Gancho de teste: faz o insert em <c>audit_log</c> falhar (só existe neste host de teste).</summary>
    public AuditFailureInterceptor AuditFailure { get; } = new();

    private string Provider => catalog switch
    {
        CatalogKind.SimulatedAsAnthropic => "anthropic",
        CatalogKind.SimulatedAsOpenAi => "openai",
        _ => "simulated",
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Orbita"] = appConnectionString ?? TestDb.AppConnectionString,
                ["Auth:DevSigning:PrivateKeyPath"] = Path.Combine(_devKeyDir, "dev.pem"),
                ["Orbita:Models:0:Provider"] = Provider,
                ["Orbita:Models:1:Provider"] = Provider,
                // Folgados por padrão: Ana e Bruno são compartilhados por toda a suíte. Os testes de limite sobrescrevem.
                ["Orbita:Limits:RequestsPerWindow"] = "100000",
                ["Orbita:Limits:MaxConcurrent"] = "1000",
            };
            if (!omitAuthConfig)
            {
                settings["Auth:Issuer"] = Issuer.Issuer;
                settings["Auth:Audience"] = Issuer.Audience;
                settings["Auth:PublicKeyPem"] = Issuer.PublicKeyPem;
            }
            if (extraConfig is not null) foreach (var (k, v) in extraConfig) settings[k] = v;
            config.AddInMemoryCollection(settings);
        });

        builder.ConfigureTestServices(services =>
        {
            // Os mesmos aliases passam a apontar para o provedor de teste; o núcleo não percebe.
            services.AddSimulatedProvider("simulated", Simulated);
            services.AddSimulatedProvider("anthropic", Simulated);
            services.AddSimulatedProvider("openai", Simulated);
            services.AddLogging(b => b.AddProvider(Logs));
            services.AddSingleton<Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor>(AuditFailure);
            if (timeProvider is not null) services.AddSingleton(timeProvider);
        });
    }

    public HttpClient ClientWith(string? token = null, string? apiKey = null)
    {
        var client = CreateClient();
        if (token is not null) client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        if (apiKey is not null) client.DefaultRequestHeaders.Add("x-api-key", apiKey);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { if (_ownsDevKeyDir && Directory.Exists(_devKeyDir)) Directory.Delete(_devKeyDir, true); } catch (IOException) { }
    }
}

/// <summary>Captura as mensagens de log formatadas, para os testes conferirem metadados e ausência de conteúdo.</summary>
public sealed class CapturingLogProvider : Microsoft.Extensions.Logging.ILoggerProvider
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _lines = new();
    public IReadOnlyList<string> Lines => _lines.ToArray();

    private readonly System.Collections.Concurrent.ConcurrentQueue<(string Line, System.Diagnostics.ActivityTraceId? TraceId)> _entries = new();

    /// <summary>Cada linha com o trace ativo no instante do log (é o que o OpenTelemetry usa para correlacionar log e trace).</summary>
    public IReadOnlyList<(string Line, System.Diagnostics.ActivityTraceId? TraceId)> Entries => _entries.ToArray();

    public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => new Capture(categoryName, _lines, _entries);
    public void Dispose() { }

    private sealed class Capture(string category, System.Collections.Concurrent.ConcurrentQueue<string> lines,
        System.Collections.Concurrent.ConcurrentQueue<(string Line, System.Diagnostics.ActivityTraceId? TraceId)> entries) : Microsoft.Extensions.Logging.ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId,
            TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = $"[{logLevel}] {category}: {formatter(state, exception)}";
            lines.Enqueue(line);
            entries.Enqueue((line, System.Diagnostics.Activity.Current?.TraceId));
        }
    }
}
