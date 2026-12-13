using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Errors;

namespace Orbita.Providers.Simulated;

/// <summary>Comportamento do Simulated, ajustável pelo teste.</summary>
public sealed class SimulatedOptions
{
    /// <summary>Atraso antes de responder (para simular lentidão).</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    /// <summary>Se definido, toda chamada falha com este erro canônico (como um adaptador real faria).</summary>
    public CanonicalError? FailWith { get; set; }

    /// <summary>Motivo de término a devolver. Padrão: <see cref="ChatFinishReason.Stop"/>.</summary>
    public ChatFinishReason? FinishReason { get; set; }

    /// <summary>Finge um provedor que reporta o uso em contadores próprios (prompt_tokens/completion_tokens).</summary>
    public bool UsageInAdditionalCounts { get; set; }

    /// <summary>Modelo no provedor recebido na última chamada (para testes de Rota).</summary>
    public string? LastModelId { get; internal set; }

    private long _calls;
    /// <summary>Quantas vezes o provedor foi chamado (usado por testes para provar que não houve chamada).</summary>
    public long Calls => Interlocked.Read(ref _calls);
    internal void CountCall() => Interlocked.Increment(ref _calls);
}

/// <summary>Adaptador determinístico: mesma entrada, mesma saída, sem rede e sem chave.</summary>
public sealed class SimulatedChatClient(SimulatedOptions options) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? chatOptions = null, CancellationToken cancellationToken = default)
    {
        options.CountCall();
        options.LastModelId = chatOptions?.ModelId;
        if (options.Delay > TimeSpan.Zero) await Task.Delay(options.Delay, cancellationToken);
        if (options.FailWith is { } error) throw new CanonicalErrorException(error);

        var list = messages.ToList();
        var lastUser = list.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? "";
        var text = $"Resposta simulada: {lastUser}";

        var input = list.Sum(m => CountWords(m.Text));
        var output = CountWords(text);
        var usage = options.UsageInAdditionalCounts
            ? new UsageDetails { AdditionalCounts = new() { ["prompt_tokens"] = input, ["completion_tokens"] = output } }
            : new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = input + output };

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            ModelId = chatOptions?.ModelId,
            FinishReason = options.FinishReason ?? ChatFinishReason.Stop,
            Usage = usage,
        };
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? chatOptions = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Streaming fora do MVA.");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { }

    private static long CountWords(string? text) =>
        string.IsNullOrWhiteSpace(text) ? 0 : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
}
