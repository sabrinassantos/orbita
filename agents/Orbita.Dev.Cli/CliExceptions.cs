namespace Orbita.Dev.Cli;

/// <summary>Uso ou entrada inválida: a CLI explica e sai com 1, sem chamar o Gateway.</summary>
public sealed class InputException(string message) : Exception(message);

/// <summary>O Gateway recusou o pedido (ou respondeu sem texto): sai com 2. Só o código estável, nunca o corpo.</summary>
public sealed class GatewayRefusedException(string code, string? requestId, int status, string? retryAfter = null)
    : Exception($"{status} {code}")
{
    public string Code { get; } = code;
    public string? RequestId { get; } = requestId;
    public int Status { get; } = status;
    public string? RetryAfter { get; } = retryAfter;
}

/// <summary>Configuração ou conexão: Gateway fora do ar, tempo esgotado, `/dev/token` indisponível. Sai com 3.</summary>
public sealed class ConnectionException(string message) : Exception(message)
{
    /// <summary>Mensagem para o Gateway fora do ar ou que não respondeu a tempo.</summary>
    public static ConnectionException Unreachable(string baseUrl, Exception e) =>
        e is TaskCanceledException
            ? new ConnectionException($"O Gateway em {baseUrl} não respondeu a tempo (ajuste ORBITA_TIMEOUT_SECONDS).")
            : new ConnectionException($"Não alcancei o Gateway em {baseUrl}. Ele está no ar? (ORBITA_GATEWAY_URL)");
}
