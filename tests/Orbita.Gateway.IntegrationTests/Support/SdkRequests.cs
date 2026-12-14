using Anthropic.Models.Messages;

namespace Orbita.Gateway.IntegrationTests.Support;

/// <summary>Pedidos do SDK usados pelos testes de contrato.</summary>
public static class SdkRequests
{
    public const string DefaultText = "Olá, mundo";

    public static MessageCreateParams Text(string model = "orbita-economico", string text = DefaultText) =>
        With(model, new UserMessageParam { Content = text });

    public static MessageCreateParams WithImage(string model = "orbita-economico") =>
        With(model, new UserMessageParam
        {
            Content = new List<ContentBlockParam>
            {
                new ImageBlockParam(new Base64ImageSource { Data = "AAAA", MediaType = MediaType.ImagePng }),
            },
        });

    private static MessageCreateParams With(string model, UserMessageParam message) => new()
    {
        Model = model,
        MaxTokens = 64,
        Messages = [message],
    };
}
