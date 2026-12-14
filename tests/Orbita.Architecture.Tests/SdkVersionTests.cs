using System.Text.RegularExpressions;

namespace Orbita.Architecture.Tests;

/// <summary>Regra de consistência entre projetos: o teste de contrato e o adaptador usam a mesma versão do SDK da Anthropic.</summary>
public partial class SdkVersionTests
{
    [GeneratedRegex("PackageReference Include=\"Anthropic\" Version=\"([^\"]+)\"")]
    private static partial Regex AnthropicPackage();

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Orbita.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Orbita.sln não encontrado acima de " + AppContext.BaseDirectory);
    }

    private static string AnthropicVersion(string csproj) =>
        AnthropicPackage().Match(File.ReadAllText(Path.Combine(RepoRoot(), csproj))).Groups[1].Value;

    [Fact]
    public void Contract_test_and_adapter_use_the_same_anthropic_sdk_version()
    {
        var adapter = AnthropicVersion("src/Orbita.Providers.Anthropic/Orbita.Providers.Anthropic.csproj");
        var tests = AnthropicVersion("tests/Orbita.Gateway.IntegrationTests/Orbita.Gateway.IntegrationTests.csproj");

        Assert.False(string.IsNullOrEmpty(adapter));
        Assert.True(adapter == tests,
            $"O pacote Anthropic do adaptador ({adapter}) e o do teste de contrato ({tests}) devem ser iguais: suba os dois juntos e rode o contrato.");
    }
}
