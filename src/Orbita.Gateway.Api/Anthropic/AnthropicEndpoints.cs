using Microsoft.Extensions.Options;
using Orbita.Gateway.Api.Auth;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Routing;
using Orbita.Gateway.Core.Telemetry;
using Orbita.Gateway.Core.Tenancy;

namespace Orbita.Gateway.Api.Anthropic;

public static class AnthropicEndpoints
{
    public const string BudgetWarningHeader = "x-orbita-budget-warning";
    private const string RetryCountHeader = "x-stainless-retry-count";

    /// <summary>O Catálogo não guarda data de criação, mas o formato de <c>/v1/models</c> da Anthropic exige o campo: vale uma data fixa.</summary>
    private const string ModelCreatedAt = "2026-01-01T00:00:00Z";

    private const string UtcTimestampFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public static void MapAnthropicEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/messages", Messages).RequireAuthorization();
        app.MapGet("/v1/models", Models).RequireAuthorization();
        app.MapGet("/v1/usage", Usage).RequireAuthorization();
    }

    private static async Task<IResult> Messages(
        HttpContext http, MessagePipeline pipeline, IOptions<AuthOptions> auth, ILoggerFactory loggers, TimeProvider time, CancellationToken ct)
    {
        var log = loggers.CreateLogger("Orbita.Gateway.Messages");
        var requestId = RequestIdMiddleware.Get(http);
        var receivedAt = time.GetUtcNow(); // o timestamp da auditoria é o recebimento, antes de ler o corpo

        var caller = CallerAccessor.FromClaims(http.User, auth.Value);
        if (caller is null) return Fail(http, CanonicalError.Unauthenticated());

        OrbitaTelemetry.RecordClientRetry(http.Request.Headers[RetryCountHeader].ToString(), caller.Frente);

        var (request, parseError) = await AnthropicRequestReader.ReadAsync(http.Request.Body, ct);
        var context = new RequestContext(requestId, caller, request) { ReceivedAt = receivedAt };

        if (parseError is not null)
        {
            // O Pedido é autenticado e tem tenant: também gera linha de auditoria (o 503 substitui o 400 se a gravação falhar).
            return Fail(http, await pipeline.CloseFailedAsync(context, parseError));
        }

        var error = await pipeline.RunAsync(context, ct);
        RequestLog.Write(log, context, error);
        if (error is not null) return Fail(http, error);

        RouteHeaders.Write(http, context.Route!);
        if (context.Budget?.Warning is { } warning) http.Response.Headers[BudgetWarningHeader] = warning.HeaderValue;
        return Results.Json(AnthropicMapper.ToResponse(context));
    }

    private static async Task<IResult> Models(
        HttpContext http, IUserDirectory directory, ICatalogStore catalog, RoutingOptions routing, IOptions<AuthOptions> auth, CancellationToken ct)
    {
        var (_, user, error) = await ResolveProvisionedUserAsync(http, directory, auth.Value, ct);
        if (error is not null) return Fail(http, error);

        // orbita-auto é reservado do núcleo e vale para todo Usuário; os demais vêm do Plano.
        var data = catalog.All
            .Where(m => user!.Plan.AllowedAliases.Contains(m.Alias))
            .Select(m => m.Alias)
            .Prepend(routing.AutoAlias)
            .Select(alias => new ModelEntry("model", alias, alias, ModelCreatedAt))
            .ToList();

        return Results.Json(new ModelsResponse(data, HasMore: false, data.FirstOrDefault()?.Id, data.LastOrDefault()?.Id));
    }

    private static async Task<IResult> Usage(
        HttpContext http, IUserDirectory directory, IUsageReader usageReader, IOptions<AuthOptions> auth, CancellationToken ct)
    {
        var (caller, user, error) = await ResolveProvisionedUserAsync(http, directory, auth.Value, ct);
        if (error is not null) return Fail(http, error);

        var usage = await usageReader.GetUsageAsync(caller!.TenantId, user!.Sub, user.Team.Id, user.Plan.MonthlyQuotaUsd, user.Team.MonthlyCapUsd, ct);
        return Results.Json(new UsageResponse(
            new UsagePeriod(usage.PeriodStart.UtcDateTime.ToString(UtcTimestampFormat), usage.PeriodEnd.UtcDateTime.ToString(UtcTimestampFormat)),
            ToDto(usage.Quota),
            ToDto(usage.TeamCap)));
    }

    private static LimitUsageDto ToDto(LimitUsage u) => new(u.Spent, u.Reserved, u.Limit, u.Percent);

    /// <summary>Quem chama (do token assinado) e o Usuário provisionado no Tenant. Erro canônico se faltar um dos dois.</summary>
    private static async Task<(Caller? Caller, UserInfo? User, CanonicalError? Error)> ResolveProvisionedUserAsync(
        HttpContext http, IUserDirectory directory, AuthOptions auth, CancellationToken ct)
    {
        var caller = CallerAccessor.FromClaims(http.User, auth);
        if (caller is null) return (null, null, CanonicalError.Unauthenticated());

        var user = await directory.FindAsync(caller.TenantId, caller.Sub, ct);
        return user is null ? (caller, null, CanonicalError.UserNotProvisioned()) : (caller, user, null);
    }

    private static IResult Fail(HttpContext http, CanonicalError error)
    {
        AnthropicErrorWriter.WriteHeaders(http, error);
        return AnthropicErrorWriter.ToResult(error, RequestIdMiddleware.Get(http));
    }
}
