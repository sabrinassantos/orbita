using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class StartupTests
{
    [Fact]
    public void Alias_pointing_to_a_provider_without_adapter_prevents_startup()
    {
        var config = new Dictionary<string, string?> { ["Orbita:Models:1:Provider"] = "gemini" }; // nenhum adaptador 'gemini' registrado
        using var factory = new GatewayFactory(extraConfig: config);

        var ex = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(ex);
        var text = Flatten(ex);
        Assert.Contains("orbita-premium", text);
        Assert.Contains("gemini", text);
    }

    [Fact]
    public void Catalog_with_duplicate_alias_prevents_startup()
    {
        var config = new Dictionary<string, string?> { ["Orbita:Models:1:Alias"] = "orbita-economico" };
        using var factory = new GatewayFactory(extraConfig: config);

        var ex = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(ex);
        Assert.Contains("duplicado", Flatten(ex));
    }

    [Fact]
    public async Task Pending_price_in_development_starts_and_logs_a_warning()
    {
        using var factory = new GatewayFactory();
        _ = factory.CreateClient();
        await Task.Delay(50);

        Assert.Contains(factory.Logs.Lines, l => l.Contains("[Warning]") && l.Contains("a preencher"));
    }

    private static string Flatten(Exception? ex) => ex is null ? "" : ex.Message + " " + Flatten(ex.InnerException);
}
