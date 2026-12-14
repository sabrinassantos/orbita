using System.Text.RegularExpressions;

namespace Orbita.Architecture.Tests;

/// <summary>Regra de consistência entre projetos: o teste de contrato, o runner de evals, a CLI Dev e o adaptador usam a mesma versão do SDK da Anthropic.</summary>
public partial class SdkVersionTests
{
    [GeneratedRegex("PackageReference Include=\"Anthropic\" Version=\"([^\"]+)\"")]
    private static partial Regex AnthropicPackage();

    private static string AnthropicVersion(string csproj) =>
        AnthropicPackage().Match(File.ReadAllText(Path.Combine(ComposeFile.RepoRoot(), csproj))).Groups[1].Value;

    [Fact]
    public void Contract_test_evals_runner_dev_cli_and_adapter_use_the_same_anthropic_sdk_version()
    {
        var adapter = AnthropicVersion("src/Orbita.Providers.Anthropic/Orbita.Providers.Anthropic.csproj");
        var tests = AnthropicVersion("tests/Orbita.Gateway.IntegrationTests/Orbita.Gateway.IntegrationTests.csproj");

        var evals = AnthropicVersion("evals/Orbita.Evals/Orbita.Evals.csproj");

        var cli = AnthropicVersion("agents/Orbita.Dev.Cli/Orbita.Dev.Cli.csproj");

        Assert.False(string.IsNullOrEmpty(adapter));
        Assert.True(adapter == cli,
            $"O pacote Anthropic do adaptador ({adapter}) e o da CLI Dev ({cli}) devem ser iguais: suba os projetos juntos e rode o contrato.");
        Assert.True(adapter == evals,
            $"O pacote Anthropic do adaptador ({adapter}) e o do runner de evals ({evals}) devem ser iguais: suba os três juntos e rode o contrato.");
        Assert.True(adapter == tests,
            $"O pacote Anthropic do adaptador ({adapter}) e o do teste de contrato ({tests}) devem ser iguais: suba os dois juntos e rode o contrato.");
    }
}
