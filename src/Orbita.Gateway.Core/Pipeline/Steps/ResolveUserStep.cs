using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Tenancy;

namespace Orbita.Gateway.Core.Pipeline;

public sealed class ResolveUserStep(IUserDirectory directory) : IPipelineStep
{
    public async Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        context.User = await directory.FindAsync(context.Caller.TenantId, context.Caller.Sub, cancellationToken);
        return context.User is null ? CanonicalError.UserNotProvisioned() : null;
    }
}
