using System.Text.Json;
using Orbita.Gateway.Api.Auth;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Pipeline;
using Orbita.Gateway.Core.Routing;
using Orbita.Gateway.Core.Tenancy;
using Microsoft.Extensions.Options;

namespace Orbita.Gateway.Api.Anthropic;

public static class AnthropicEndpoints
{
    public static void MapAnthropicEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/v1/messages", Messages).RequireAuthorization();
        app.MapGet("/v1/models", Models).RequireAuthorization();
    }

    private static async Task<IResult> Messages(
        HttpContext http, MessagePipeline pipeline, IOptions<AuthOptions> auth, ILoggerFactory loggers, CancellationToken ct)
    {
        var log = loggers.CreateLogger("Orbita.Gateway.Messages");
        var requestId = RequestIdMiddleware.Get(http);

        var caller = CallerAccessor.FromClaims(http.User, auth.Value);
        if (caller is null) return Fail(http, CanonicalError.Unauthenticated());

        MessageRequest request;
        try
        {
            using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct);
            request = AnthropicMapper.ToCanonical(doc.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            // JSON malformado ou texto que não é UTF-8 válido: erro do cliente, nunca 500.
            return Fail(http, CanonicalError.InvalidRequest("Corpo JSON inválido (confira a sintaxe e a codificação UTF-8)."));
        }
        catch (CanonicalErrorException ex)
        {
            return Fail(http, ex.Error);
        }

        var context = new RequestContext(requestId, caller, request);
        var error = await pipeline.RunAsync(context, ct);

        // Só metadados: nunca o conteúdo do prompt nem da resposta.
        log.LogInformation(
            "pedido request_id={RequestId} tenant_id={TenantId} team_id={TeamId} user_id={UserId} frente={Frente} alias={Alias} route_alias={RouteAlias} route_reason={RouteReason} estimated_input_tokens={EstimatedInputTokens} status={Status} code={Code}",
            requestId, caller.TenantId, context.User?.Team.Id, caller.Sub, caller.Frente ?? "sem_frente",
            context.Model?.Alias ?? request.Model, context.Route?.Alias, context.Route?.Reason, context.EstimatedInputTokens, error?.Status ?? 200, error?.Code ?? "ok");

        if (error is not null) return Fail(http, error);
        RouteHeaders.Write(http, context.Route!);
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

    private static IResult Fail(HttpContext http, CanonicalError error)
    {
        http.Response.Headers[AnthropicErrorWriter.ErrorCodeHeader] = error.Code;
        return AnthropicErrorWriter.ToResult(error, RequestIdMiddleware.Get(http));
    }
}
