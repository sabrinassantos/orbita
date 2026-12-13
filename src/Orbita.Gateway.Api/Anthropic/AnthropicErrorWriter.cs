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

    public static IResult ToResult(CanonicalError error, string requestId) =>
        Results.Json(
            new
            {
                type = "error",
                error = new { type = ErrorType(error.Status), code = error.Code, message = error.Message },
                request_id = requestId,
            },
            statusCode: error.Status,
            contentType: "application/json");

    public static Task WriteAsync(HttpContext context, CanonicalError error)
    {
        context.Response.Headers[ErrorCodeHeader] = error.Code;
        return ToResult(error, RequestIdMiddleware.Get(context)).ExecuteAsync(context);
    }
}
