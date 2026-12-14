using System.Text.Json;
using Orbita.Gateway.Api.Auth;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Routing;
using Orbita.Gateway.Core.Telemetry;
using Orbita.Gateway.Core.Tenancy;
using Microsoft.Extensions.Options;

namespace Orbita.Gateway.Api.Anthropic;

public static class AnthropicEndpoints
{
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

        // O header é do cliente: só um inteiro maior que 0 conta, e nunca muda o resultado do Pedido.
        if (OrbitaTelemetry.IsRetry(http.Request.Headers["x-stainless-retry-count"].ToString())) OrbitaTelemetry.RecordClientRetry(caller.Frente);

        MessageRequest request;
        CanonicalError? parseError = null;
        try
        {
            using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct);
            request = AnthropicMapper.ToCanonical(doc.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            // JSON malformado ou texto que não é UTF-8 válido: erro do cliente, nunca 500.
            request = new MessageRequest();
            parseError = CanonicalError.InvalidRequest("Corpo JSON inválido (confira a sintaxe e a codificação UTF-8).");
        }
        catch (CanonicalErrorException ex)
        {
            request = new MessageRequest();
            parseError = ex.Error;
        }

        if (parseError is not null)
        {
            // O Pedido é autenticado e tem tenant: também gera linha de auditoria (o 503 substitui o 400 se a gravação falhar).
            var failed = await pipeline.CloseFailedAsync(new RequestContext(requestId, caller, request) { ReceivedAt = receivedAt }, parseError);
            return Fail(http, failed);
        }

        var context = new RequestContext(requestId, caller, request) { ReceivedAt = receivedAt };
        var error = await pipeline.RunAsync(context, ct);

        RequestLog.Write(log, context, request.Model, error);

        if (context.Usage is { CacheTokens: > 0 } usage)
            log.LogWarning("tokens de cache cobrados pelo preço de entrada request_id={RequestId} cache_tokens={CacheTokens}", requestId, usage.CacheTokens);

        if (error is not null) return Fail(http, error);
        RouteHeaders.Write(http, context.Route!);
        if (context.BudgetWarning is { } warning) http.Response.Headers[BudgetWarningHeader] = warning.HeaderValue;
        return Results.Json(AnthropicMapper.ToResponse(context));
    }

    private static async Task<IResult> Models(
        HttpContext http, IUserDirectory directory, ICatalogStore catalog, RoutingOptions routing, IOptions<AuthOptions> auth, CancellationToken ct)
    {
        var caller = CallerAccessor.FromClaims(http.User, auth.Value);
        if (caller is null) return Fail(http, CanonicalError.Unauthenticated());

        var user = await directory.FindAsync(caller.TenantId, caller.Sub, ct);
        if (user is null) return Fail(http, CanonicalError.UserNotProvisioned());

        // orbita-auto é reservado do núcleo e vale para todo Usuário; os demais vêm do Plano.
        var data = catalog.All
            .Where(m => user.Plan.AllowedAliases.Contains(m.Alias))
            .Select(m => m.Alias)
            .Prepend(routing.AutoAlias)
            .Select(alias => new { type = "model", id = alias, display_name = alias, created_at = "2026-01-01T00:00:00Z" })
            .ToList();

        return Results.Json(new
        {
            data,
            has_more = false,
            first_id = data.FirstOrDefault()?.id,
            last_id = data.LastOrDefault()?.id,
        });
    }

    public const string BudgetWarningHeader = "x-orbita-budget-warning";

    private static async Task<IResult> Usage(
        HttpContext http, IUserDirectory directory, IBudgetLedger ledger, IOptions<AuthOptions> auth, CancellationToken ct)
    {
        var caller = CallerAccessor.FromClaims(http.User, auth.Value);
        if (caller is null) return Fail(http, CanonicalError.Unauthenticated());

        var user = await directory.FindAsync(caller.TenantId, caller.Sub, ct);
        if (user is null) return Fail(http, CanonicalError.UserNotProvisioned());

        var usage = await ledger.GetUsageAsync(caller.TenantId, user.Sub, user.Team.Id, user.Plan.MonthlyQuotaUsd, user.Team.MonthlyCapUsd, ct);
        static object Part(LimitUsage u) => new { spent_usd = u.Spent, reserved_usd = u.Reserved, limit_usd = u.Limit, percent = u.Percent };
        return Results.Json(new
        {
            period = new { start = usage.PeriodStart.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), end = usage.PeriodEnd.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") },
            quota = Part(usage.Quota),
            team_cap = Part(usage.TeamCap),
        });
    }

    private static IResult Fail(HttpContext http, CanonicalError error)
    {
        AnthropicErrorWriter.WriteHeaders(http, error);
        return AnthropicErrorWriter.ToResult(error, RequestIdMiddleware.Get(http));
    }
}
