using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Costing;

namespace Orbita.Gateway.UnitTests.Core;

public class CatalogAndCostTests
{
    private static CatalogEntryOptions Entry(string alias = "orbita-economico", string provider = "simulated", bool pending = false) => new()
    {
        Alias = alias, Provider = provider, UpstreamModel = "m", InputPricePerMTok = 1m, OutputPricePerMTok = 5m,
        MaxInputTokens = 1000, PricePending = pending,
    };

    private static readonly string[] Providers = ["simulated"];

    [Fact]
    public void Valid_catalog_has_no_errors()
    {
        var r = CatalogValidator.Validate([Entry(), Entry("orbita-premium")], Providers, isDevelopment: false);
        Assert.True(r.IsValid);
        Assert.Equal(2, r.Models.Count);
    }

    [Fact]
    public void Provider_without_adapter_names_the_alias()
    {
        var r = CatalogValidator.Validate([Entry(provider: "openai")], Providers, true);
        Assert.False(r.IsValid);
        Assert.Contains(r.Errors, e => e.Contains("orbita-economico") && e.Contains("openai"));
    }

    [Fact]
    public void Missing_price_or_max_input_tokens_is_an_error()
    {
        var noPrice = Entry(); noPrice.InputPricePerMTok = null;
        var noMax = Entry("orbita-premium"); noMax.MaxInputTokens = null;
        var r = CatalogValidator.Validate([noPrice, noMax], Providers, true);
        Assert.Contains(r.Errors, e => e.Contains("preço"));
        Assert.Contains(r.Errors, e => e.Contains("MaxInputTokens"));
    }

    [Fact]
    public void Duplicate_alias_is_an_error()
    {
        var r = CatalogValidator.Validate([Entry(), Entry()], Providers, true);
        Assert.Contains(r.Errors, e => e.Contains("duplicado"));
    }

    [Fact]
    public void Pending_price_is_a_warning_in_development_and_an_error_elsewhere()
    {
        var dev = CatalogValidator.Validate([Entry(pending: true)], Providers, isDevelopment: true);
        Assert.True(dev.IsValid);
        Assert.Single(dev.Warnings);

        var prod = CatalogValidator.Validate([Entry(pending: true)], Providers, isDevelopment: false);
        Assert.False(prod.IsValid);
    }

    [Fact]
    public void Cost_uses_catalog_prices()
    {
        var model = new ModelDefinition("orbita-economico", "simulated", "m", 3m, 15m, 1000, null, false);
        var cost = CostCalculator.Cost(model, new TokenUsage(1000, 500));
        Assert.Equal(1000 * 3m / 1_000_000m + 500 * 15m / 1_000_000m, cost);
        Assert.Equal(0.0105m, cost);
    }

    [Fact]
    public void Alias_pointing_to_anthropic_without_the_adapter_registered_fails_citing_alias_and_provider()
    {
        var entries = new[]
        {
            new CatalogEntryOptions { Alias = "orbita-economico", Provider = "anthropic", UpstreamModel = "m", InputPricePerMTok = 1, OutputPricePerMTok = 5, MaxInputTokens = 1000 },
        };

        var result = CatalogValidator.Validate(entries, ["simulated"], isDevelopment: false);

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Contains("orbita-economico", error);
        Assert.Contains("anthropic", error);
    }
}
