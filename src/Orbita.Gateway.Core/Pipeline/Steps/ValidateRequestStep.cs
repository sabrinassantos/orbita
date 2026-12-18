using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Pipeline;

public sealed class ValidateRequestStep : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var r = context.Request;
        if (string.IsNullOrWhiteSpace(r.Model)) return Invalid("O campo 'model' é obrigatório.");
        if (r.Messages.Count == 0) return Invalid("O campo 'messages' é obrigatório.");
        if (r.Options.MaxOutputTokens is null or <= 0) return Invalid("O campo 'max_tokens' é obrigatório e deve ser positivo.");
        return Task.FromResult(r.HasUnsupportedContent ? CanonicalError.UnsupportedContent() : (CanonicalError?)null);

        static Task<CanonicalError?> Invalid(string message) => Task.FromResult<CanonicalError?>(CanonicalError.InvalidRequest(message));
    }
}
