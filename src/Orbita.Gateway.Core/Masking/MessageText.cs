using Microsoft.Extensions.AI;

namespace Orbita.Gateway.Core.Masking;

public static class MessageText
{
    /// <summary>Aplica <paramref name="map"/> ao texto de cada bloco de texto das mensagens, no lugar.</summary>
    public static void MapText(this IEnumerable<ChatMessage> messages, Func<string, string> map)
    {
        foreach (var message in messages)
            foreach (var content in message.Contents.OfType<TextContent>())
                content.Text = map(content.Text);
    }
}
