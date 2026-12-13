using Microsoft.Extensions.DependencyInjection;
using Orbita.Gateway.Core.Features;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>Variável de ambiente é estado do processo: esta coleção roda sozinha, sem paralelismo com as outras.</summary>
[CollectionDefinition("ProcessEnvironment", DisableParallelization = true)]
public class ProcessEnvironmentCollection;

[Collection("ProcessEnvironment")]
public class FeatureFlagsEnvironmentTests
{
    [Theory]
    [InlineData("FeatureManagement__BudgetBlocking", Feature.BudgetBlocking, Feature.SecretMasking)]
    [InlineData("FeatureManagement__SecretMasking", Feature.SecretMasking, Feature.BudgetBlocking)]
    public async Task Environment_variable_with_double_underscore_overrides_the_appsettings_default(
        string variable, Feature off, Feature stillOn)
    {
        var previous = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, "false");
        try
        {
            using var factory = new GatewayFactory(); // appsettings.json declara as duas como true
            _ = factory.CreateClient();
            var flags = factory.Services.GetRequiredService<IFeatureFlags>();

            Assert.False(await flags.IsEnabledAsync(off));
            Assert.True(await flags.IsEnabledAsync(stillOn));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }
}
