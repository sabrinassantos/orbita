using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;
using Orbita.Gateway.Api;
using Orbita.Gateway.Core.Features;

namespace Orbita.Gateway.UnitTests.Api;

public class ConfigurationFeatureFlagsTests
{
    private static ConfigurationFeatureFlags Flags(Dictionary<string, string?> values)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection().AddSingleton<IConfiguration>(config).AddFeatureManagement().Services;
        return new ConfigurationFeatureFlags(services.BuildServiceProvider().GetRequiredService<IFeatureManager>());
    }

    [Fact]
    public async Task Adapter_returns_true_for_an_enabled_flag_and_false_for_a_disabled_one()
    {
        var flags = Flags(new() { ["FeatureManagement:BudgetBlocking"] = "true", ["FeatureManagement:SecretMasking"] = "false" });

        Assert.True(await flags.IsEnabledAsync(Feature.BudgetBlocking));
        Assert.False(await flags.IsEnabledAsync(Feature.SecretMasking));
    }

    [Fact]
    public async Task Adapter_rejects_a_value_outside_the_enum_instead_of_returning_false()
    {
        var flags = Flags(new() { ["FeatureManagement:BudgetBlocking"] = "true" });

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await flags.IsEnabledAsync((Feature)99));
    }

    [Fact]
    public async Task Adapter_reads_the_configuration_on_every_query_without_its_own_cache()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["FeatureManagement:BudgetBlocking"] = "true" })
            .Build(); // IConfigurationRoot
        var services = new ServiceCollection().AddSingleton<IConfiguration>(config).AddFeatureManagement().Services;
        var flags = new ConfigurationFeatureFlags(services.BuildServiceProvider().GetRequiredService<IFeatureManager>());

        Assert.True(await flags.IsEnabledAsync(Feature.BudgetBlocking));
        config["FeatureManagement:BudgetBlocking"] = "false";
        config.Reload(); // sinaliza a recarga, como uma fonte reapresentável (arquivo, variável) faria
        Assert.False(await flags.IsEnabledAsync(Feature.BudgetBlocking));
    }
}
