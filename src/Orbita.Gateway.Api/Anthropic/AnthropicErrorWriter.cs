using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Api.Anthropic;

/// <summary>
/// Única função de borda que traduz o erro canônico para o formato de erro da API da Anthropic:
/// <c>error.type</c>, <c>error.code</c>, <c>request_id</c> e o header <c>x-orbita-error-code</c>.
/// </summary>
public static class AnthropicErrorWriter
{
    public const string ErrorCodeHeader = "x-orbita-error-code";

    public static string ErrorType(int status) => status switch
    {
        400 => "invalid_request_error",
        401 => "authentication_error",
        403 => "permission_error",
        404 => "not_found_error",
        429 => "rate_limit_error",
        _ => "api_error",
    };

    public const string RetryAfterHeader = "retry-after";

    public static IResult ToResult(CanonicalError error, string requestId)
    {
        var detail = new Dictionary<string, object?>
        {
            ["type"] = ErrorType(error.Status),
            ["code"] = error.Code,
            ["message"] = error.Message,
        };
        if (error.Limit is not null) detail["limit"] = error.Limit;
        return Results.Json(
            new { type = "error", error = detail, request_id = requestId },
            statusCode: error.Status,
            contentType: "application/json");
    }

    /// <summary>Escreve os headers do erro (<c>x-orbita-error-code</c> e, quando houver, <c>retry-after</c>).</summary>
    public static void WriteHeaders(HttpContext context, CanonicalError error)
    {
        context.Response.Headers[ErrorCodeHeader] = error.Code;
        if (error.RetryAfterSeconds is { } seconds) context.Response.Headers[RetryAfterHeader] = seconds.ToString();
    }

    public static Task WriteAsync(HttpContext context, CanonicalError error)
    {
        WriteHeaders(context, error);
        return ToResult(error, RequestIdMiddleware.Get(context)).ExecuteAsync(context);
    }
}
