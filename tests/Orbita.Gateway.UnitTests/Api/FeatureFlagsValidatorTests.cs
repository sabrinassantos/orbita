using Microsoft.Extensions.Configuration;
using Orbita.Gateway.Api;

namespace Orbita.Gateway.UnitTests.Api;

public class FeatureFlagsValidatorTests
{
    private static FeatureFlagsValidation Validate(Dictionary<string, string?> values) =>
        FeatureFlagsValidator.Validate(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

    [Fact]
    public void Both_flags_declared_as_booleans_are_valid_and_listed()
    {
        var result = Validate(new() { ["FeatureManagement:BudgetBlocking"] = "true", ["FeatureManagement:SecretMasking"] = "false" });

        Assert.True(result.IsValid);
        Assert.Equal(["BudgetBlocking=True", "SecretMasking=False"], result.Entries);
    }

    [Fact]
    public void Missing_flag_is_reported_by_name()
    {
        var result = Validate(new() { ["FeatureManagement:SecretMasking"] = "true" });

        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.StartsWith("BudgetBlocking") && p.Contains("ausente"));
    }

    [Theory]
    [InlineData("talvez")]
    [InlineData("1")]
    [InlineData("")]
    public void Non_boolean_value_is_reported_by_name(string raw)
    {
        var result = Validate(new() { ["FeatureManagement:BudgetBlocking"] = "true", ["FeatureManagement:SecretMasking"] = raw });

        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.StartsWith("SecretMasking") && p.Contains("inválido"));
    }

    [Fact]
    public void Unknown_extra_flag_is_ignored()
    {
        var result = Validate(new()
        {
            ["FeatureManagement:BudgetBlocking"] = "true",
            ["FeatureManagement:SecretMasking"] = "true",
            ["FeatureManagement:Experimental"] = "true",
        });

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Entries, v => v.Contains("Experimental"));
    }

    [Fact]
    public void Object_format_with_filters_gets_a_specific_message_instead_of_missing()
    {
        var result = Validate(new()
        {
            ["FeatureManagement:BudgetBlocking:EnabledFor:0:Name"] = "AlwaysOn",
            ["FeatureManagement:SecretMasking"] = "true",
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.StartsWith("BudgetBlocking") && p.Contains("não suportado"));
        Assert.DoesNotContain(result.Problems, p => p.Contains("ausente"));
    }
}
