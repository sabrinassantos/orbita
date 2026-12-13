using Microsoft.Extensions.AI;

namespace Orbita.Gateway.Core.Routing;

/// <summary>
/// Estimador de tokens único do núcleo: caracteres do texto (incluindo <c>system</c>) divididos por
/// <c>CharsPerToken</c>, arredondado para cima. Serve a Rota e o <c>MaxInputTokens</c> (e, depois, a Reserva).
/// Superestimar é seguro: a Liquidação devolve a diferença.
/// </summary>
public static class TokenEstimator
{
    public static int Estimate(IEnumerable<ChatMessage> messages, int charsPerToken)
    {
        if (charsPerToken < 1) throw new ArgumentOutOfRangeException(nameof(charsPerToken));
        long chars = 0;
        foreach (var m in messages) chars += m.Text?.Length ?? 0;
        return (int)Math.Min(int.MaxValue, (chars + charsPerToken - 1) / charsPerToken);
    }
}
