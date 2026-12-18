using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Orbita.Gateway.Api.Anthropic;
using Orbita.Gateway.Api.Auth;
using Orbita.Gateway.Core.Audit;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Features;
using Orbita.Gateway.Core.Masking;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Providers;
using Orbita.Gateway.Core.Routing;
using Orbita.Gateway.Core.Tenancy;
using Orbita.Gateway.Data.Persistence;

namespace Orbita.Gateway.Api;

public static class ServiceRegistration
{
    /// <summary>
    /// Composição do Gateway. A configuração é lida de forma preguiçosa (pelo DI), para que variáveis de ambiente
    /// e sobrescritas de teste valham. Adaptadores de provedor são registrados à parte (ver <c>Program.cs</c>).
    /// </summary>
    public static IServiceCollection AddOrbitaGateway(this IServiceCollection services)
    {
        services.AddOrbitaAuthOptions();
        services.AddOrbitaPersistence();
        services.AddOrbitaBudgetAndResilience();
        services.AddOrbitaCatalogAndProviders();
        services.AddOrbitaFeatureFlags();
        services.AddOrbitaPipeline();
        services.AddOrbitaStartupChecks();
        services.AddOrbitaAuthentication();
        return services;
    }

    /// <summary>Registra um objeto de opções lido da seção de configuração, de forma preguiçosa (pelo DI), com os padrões do tipo se a seção não existir.</summary>
    private static void AddConfigured<T>(this IServiceCollection services, string section) where T : class, new() =>
        services.AddSingleton(sp => sp.GetRequiredService<IConfiguration>().GetSection(section).Get<T>() ?? new T());

    private static void AddOrbitaAuthOptions(this IServiceCollection services)
    {
        services.AddOptions<AuthOptions>().BindConfiguration(AuthOptions.Section);
        services.AddSingleton<AuthKeys>();
    }

    // Banco: sempre com o papel da aplicação (nunca o dono).
    private static void AddOrbitaPersistence(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
            NpgsqlDataSource.Create(sp.GetRequiredService<IConfiguration>().GetConnectionString("Orbita")
                ?? throw new InvalidOperationException("ConnectionStrings:Orbita não configurada.")));
        services.AddSingleton<TenantScopedDbContextFactory>();
        services.AddSingleton<IUserDirectory, UserDirectory>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IBudgetLedger, BudgetLedger>();
        services.AddSingleton<IUsageReader>(sp => sp.GetRequiredService<IBudgetLedger>());
    }

    // Orçamento, limites de vazão e resiliência (validados na inicialização: BudgetStartupCheck).
    private static void AddOrbitaBudgetAndResilience(this IServiceCollection services)
    {
        services.AddConfigured<BudgetOptions>(BudgetOptions.Section);
        services.AddConfigured<LimitsOptions>(LimitsOptions.Section);
        services.AddConfigured<ResilienceOptions>(ResilienceOptions.Section);
    }

    // Catálogo (global, em configuração), validado na inicialização, e a fábrica de clientes de provedor com timeout e retry.
    private static void AddOrbitaCatalogAndProviders(this IServiceCollection services)
    {
        services.AddSingleton<ICatalogStore>(CreateCatalog);
        services.AddSingleton<ChatClientFactory>();
        services.AddSingleton<IChatClientFactory>(sp => new ResilientChatClientFactory(
            sp.GetRequiredService<ChatClientFactory>(), sp.GetRequiredService<ResilienceOptions>(), sp.GetRequiredService<TimeProvider>()));
        services.AddConfigured<RoutingOptions>(RoutingOptions.Section);
    }

    private static InMemoryCatalogStore CreateCatalog(IServiceProvider sp)
    {
        var config = sp.GetRequiredService<IConfiguration>();
        var entries = config.GetSection("Orbita:Models").Get<List<CatalogEntryOptions>>() ?? [];
        var providers = sp.GetRequiredService<IChatClientFactory>().RegisteredProviders;
        var result = CatalogValidator.Validate(entries, providers, sp.GetRequiredService<IHostEnvironment>().IsDevelopment());

        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Orbita.Gateway.Catalog");
        foreach (var w in result.Warnings) log.LogWarning("{Warning}", w);
        if (!result.IsValid)
            throw new InvalidOperationException("Catálogo inválido: " + string.Join(" | ", result.Errors));
        return new InMemoryCatalogStore(result.Models);
    }

    // Feature flags: seção FeatureManagement, sem cache próprio. Validadas na inicialização (FeatureFlagsStartupCheck).
    private static void AddOrbitaFeatureFlags(this IServiceCollection services)
    {
        services.AddFeatureManagement();
        services.AddSingleton<IFeatureFlags, ConfigurationFeatureFlags>();
    }

    /// <summary>Os passos do pipeline. A ordem de registro é a ordem de execução (há teste que a fixa: <c>PipelineOrderTests</c>).</summary>
    private static void AddOrbitaPipeline(this IServiceCollection services)
    {
        services.AddSingleton<IPipelineStep, ResolveUserStep>();
        services.AddSingleton<IPipelineStep, StreamingStep>();
        services.AddSingleton<IPipelineStep, ValidateRequestStep>();
        services.AddSingleton<IPipelineStep, MaskingStep>();
        services.AddSingleton<IPipelineStep, EstimateTokensStep>();
        services.AddSingleton<IPipelineStep, RouteStep>();
        services.AddSingleton<IPipelineStep, InputSizeStep>();
        services.AddSingleton<IPipelineStep, LimitAndReserveStep>();
        services.AddSingleton<IPipelineStep, ProviderCallStep>();
        services.AddSingleton<IPipelineStep, CostStep>();
        services.AddSingleton<IPipelineStep, RestoreStep>();
        services.AddConfigured<AuditOptions>(AuditOptions.Section);
        services.AddSingleton<IAuditContingencyReporter, LogAuditContingencyReporter>();
        services.AddSingleton<RequestCloser>();
        services.AddSingleton<MessagePipeline>();
    }

    private static void AddOrbitaStartupChecks(this IServiceCollection services)
    {
        services.AddHostedService<StartupValidation>();
        services.AddHostedService<FeatureFlagsStartupCheck>();
        services.AddHostedService<BudgetStartupCheck>();
        services.AddHostedService<AuditStartupCheck>();
    }

    private static void AddOrbitaAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthOptions>, AuthKeys>(ConfigureJwt);
        services.AddAuthorization();
    }

    private static void ConfigureJwt(JwtBearerOptions jwt, IOptions<AuthOptions> options, AuthKeys keys)
    {
        var o = options.Value;
        jwt.MapInboundClaims = false;
        if (keys.UsesAuthority) jwt.Authority = o.Authority;

        jwt.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = o.Issuer,
            ValidateAudience = true,
            ValidAudience = o.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = TimeSpan.FromSeconds(o.ClockSkewSeconds),
            IssuerSigningKey = keys.ValidationKey,
        };

        jwt.Events = new JwtBearerEvents
        {
            // O mesmo token vale em Authorization: Bearer e em x-api-key (SDK oficial da Anthropic).
            OnMessageReceived = ctx =>
            {
                if (string.IsNullOrEmpty(ctx.Token) && ctx.Request.Headers.Authorization.Count == 0
                    && ctx.Request.Headers.TryGetValue("x-api-key", out var key) && !string.IsNullOrWhiteSpace(key))
                    ctx.Token = key.ToString();
                return Task.CompletedTask;
            },
            OnChallenge = ctx =>
            {
                ctx.HandleResponse();
                return AnthropicErrorWriter.WriteAsync(ctx.HttpContext, CanonicalError.Unauthenticated());
            },
            OnForbidden = ctx => AnthropicErrorWriter.WriteAsync(ctx.HttpContext, new CanonicalError(403, "forbidden", "Acesso negado.")),
        };
    }

    /// <summary>Falha cedo: autenticação e Catálogo inválidos impedem a inicialização.</summary>
    private sealed class StartupValidation(AuthKeys keys, ICatalogStore catalog, RoutingOptions routing) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            _ = keys;
            var errors = routing.Validate(catalog.All.Select(m => m.Alias).ToList());
            if (errors.Count > 0)
                throw new InvalidOperationException("Rota inválida: " + string.Join(" | ", errors));
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
