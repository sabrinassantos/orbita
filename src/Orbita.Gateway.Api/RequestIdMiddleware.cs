namespace Orbita.Gateway.Api;

/// <summary>Gera o request_id do pedido logo na entrada, para que todo erro (inclusive 401) o carregue.</summary>
public sealed class RequestIdMiddleware(RequestDelegate next)
{
    public const string ItemKey = "orbita.request_id";
    public const string HeaderName = "x-orbita-request-id";

    public async Task InvokeAsync(HttpContext context)
    {
        var id = "req_" + Guid.NewGuid().ToString("N");
        context.Items[ItemKey] = id;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = id;
            return Task.CompletedTask;
        });
        await next(context);
    }

    public static string Get(HttpContext context) =>
        context.Items.TryGetValue(ItemKey, out var v) && v is string s ? s : "req_unknown";
}
