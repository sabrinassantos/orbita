using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Orbita.Gateway.Core.Features;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class FeatureFlagsTests
{
    [Fact]
    public async Task Repository_defaults_enable_both_flags()
    {
        using var factory = new GatewayFactory();
        _ = factory.CreateClient();
        var flags = factory.Services.GetRequiredService<IFeatureFlags>();

        Assert.True(await flags.IsEnabledAsync(Feature.BudgetBlocking));
        Assert.True(await flags.IsEnabledAsync(Feature.SecretMasking));
    }

    [Theory]
    [InlineData(Feature.BudgetBlocking, Feature.SecretMasking)]
    [InlineData(Feature.SecretMasking, Feature.BudgetBlocking)]
    public async Task Configuration_override_turns_off_only_that_flag(Feature off, Feature stillOn)
    {
        using var factory = new GatewayFactory(extraConfig: new() { [$"FeatureManagement:{off}"] = "false" });
        _ = factory.CreateClient();
        var flags = factory.Services.GetRequiredService<IFeatureFlags>();

        Assert.False(await flags.IsEnabledAsync(off));
        Assert.True(await flags.IsEnabledAsync(stillOn));
    }

    [Fact]
    public void Missing_flag_prevents_startup_and_names_it()
    {
        using var factory = new GatewayFactory(extraConfig: new() { ["FeatureManagement:BudgetBlocking"] = null });

        var ex = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(ex);
        Assert.Contains("BudgetBlocking", Flatten(ex));
    }

    [Fact]
    public void Non_boolean_flag_prevents_startup_and_names_it()
    {
        using var factory = new GatewayFactory(extraConfig: new() { ["FeatureManagement:SecretMasking"] = "talvez" });

        var ex = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(ex);
        Assert.Contains("SecretMasking", Flatten(ex));
    }

    [Fact]
    public async Task Unknown_extra_flag_is_ignored_and_startup_logs_the_known_flags()
    {
        using var factory = new GatewayFactory(extraConfig: new() { ["FeatureManagement:Experimental"] = "true" });
        _ = factory.CreateClient();
        await Task.Delay(50);

        Assert.Contains(factory.Logs.Lines, l => l.Contains("BudgetBlocking=True") && l.Contains("SecretMasking=True"));
        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains("Experimental"));
    }

    [Fact]
    public async Task Responses_do_not_expose_flag_state()
    {
        using var factory = new GatewayFactory();
        using var client = factory.ClientWith(factory.Issuer.Token(TestIssuer.AnaSub, "vertice"));

        var response = await client.GetAsync("/v1/models");
        var body = await response.Content.ReadAsStringAsync();

        Assert.True(response.IsSuccessStatusCode);
        Assert.DoesNotContain(response.Headers, h => h.Key.Contains("flag", StringComparison.OrdinalIgnoreCase)
            || h.Key.Contains("feature", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain("BudgetBlocking", body);
        Assert.DoesNotContain("SecretMasking", body);
    }

    [Fact]
    public async Task Request_log_does_not_contain_the_message_text()
    {
        using var factory = new GatewayFactory();
        await factory.ClientWith(factory.Issuer.Bruno()).PostMessages(ApiHelpers.Message("orbita-auto", text: "SEGREDO-DA-ATA-XYZ"));

        Assert.DoesNotContain(factory.Logs.Lines, l => l.Contains("SEGREDO-DA-ATA-XYZ"));
    }

    private static string Flatten(Exception? ex) => ex is null ? "" : ex.Message + " " + Flatten(ex.InnerException);
}
