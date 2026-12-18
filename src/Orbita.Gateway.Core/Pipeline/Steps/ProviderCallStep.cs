using System.Diagnostics;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Orbita.Gateway.Core.Errors;
using Orbita.Gateway.Core.Providers;
using Orbita.Gateway.Core.Telemetry;

namespace Orbita.Gateway.Core.Pipeline;

/// <summary>Chama o Provedor por <see cref="IChatClient"/> e guarda a resposta. Uso e custo são do <see cref="CostStep"/>.</summary>
public sealed class ProviderCallStep(IChatClientFactory clients, ILogger<ProviderCallStep> logger) : IPipelineStep
{
    // Sem a exceção em si: a mensagem e a pilha podem carregar trecho do corpo do Pedido, e conteúdo nunca vai a log.
    private static readonly Action<ILogger, string, string, string, Exception?> LogProviderFailure = LoggerMessage.Define<string, string, string>(
        LogLevel.Error, new EventId(1, "provider_call_failed"),
        "provider_call_failed request_id={RequestId} provider={Provider} exception_type={ExceptionType}");

    public async Task<CanonicalError?> ExecuteAsync(RequestContext context, CancellationToken cancellationToken)
    {
        var model = context.Model!;
        var options = context.Request.Options.Clone();
        options.ModelId = model.UpstreamModel;
        // Nesta versão `tools` só serve de sinal da Rota: nunca vai ao Provedor, seja qual for o adaptador.
        options.Tools = null;
        options.ToolMode = null;

        ChatResponse response;
        using var span = OrbitaTelemetry.StartProviderCall(model.Provider, model.UpstreamModel);
        try
        {
            // A fábrica já entrega o cliente com timeout e retry (ResilientChatClientFactory).
            response = await clients.Get(model.Provider).GetResponseAsync(context.Request.Messages, options, cancellationToken);
        }
        catch (CanonicalErrorException ex)
        {
            return ex.Error;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // A liberação da Reserva é do pipeline. Só o tipo da exceção vai ao span e ao log, para a falha não sumir sem rastro.
            LogProviderFailure(logger, context.RequestId, model.Provider, ex.GetType().Name, null);
            span?.SetTag(TelemetrySpans.ExceptionTypeTag, ex.GetType().Name);
            span?.SetStatus(ActivityStatusCode.Error, ErrorCodes.ProviderError);
            return CanonicalError.ProviderError();
        }

        context.Response = response;
        return null;
    }
}
