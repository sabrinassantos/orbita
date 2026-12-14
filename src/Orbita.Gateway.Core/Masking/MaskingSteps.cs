using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Features;
using Orbita.Gateway.Core.Pipeline;

namespace Orbita.Gateway.Core.Masking;

/// <summary>
/// Mascara o texto de todas as mensagens (inclusive <c>system</c> e as do papel <c>assistant</c> do histórico: o Provedor
/// lê o histórico inteiro) antes da Rota. Assim o estimador, a Rota, o <c>MaxInputTokens</c> e a Reserva leem o texto mascarado.
/// </summary>
public sealed class MaskingStep(IFeatureFlags flags) : IPipelineStep
{
    public async Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        // Desligada, só os segredos deixam de ser mascarados; CPF e e-mail nunca são opcionais.
        var secrets = await flags.IsEnabledAsync(Feature.SecretMasking, cancellationToken);
        var session = new MaskSession();
        context.Masking = session;

        try
        {
            context.Request.Messages.MapText(text => PiiMasker.Mask(text, session, secrets));
        }
        catch (CanonicalErrorException ex)
        {
            return ex.Error;
        }
        return null;
    }
}

/// <summary>Desfaz a troca no texto da resposta (sem streaming), para qualquer Provedor. Token desconhecido fica como veio.</summary>
public sealed class RestoreStep : IPipelineStep
{
    public Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        if (context.Masking is { HasEntries: true } session && context.Response is { } response)
            response.Messages.MapText(session.Restore);
        return Task.FromResult<CanonicalError?>(null);
    }
}
