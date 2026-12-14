using System.Text.RegularExpressions;

namespace Orbita.Architecture.Tests;

/// <summary>Regras do compose para os evals (spec <c>quality-evals</c>): lê o arquivo, sem Docker.</summary>
public partial class ComposeEvalsTests
{
    [GeneratedRegex(@"sk-ant-[A-Za-z0-9_-]{8,}")]
    private static partial Regex LiteralKey();

    private static string Block() => string.Join('\n', ComposeFile.Service("evals"));

    [Fact]
    public void The_evals_service_is_opt_in_through_its_own_profile()
    {
        var block = Block();
        Assert.Matches(@"profiles:\s*\[""evals""\]", block);
        // Fora do perfil, `docker compose up` não o sobe: nenhum outro serviço depende dele.
        var all = File.ReadAllText(Path.Combine(ComposeFile.RepoRoot(), "infra", "docker-compose.yml"));
        Assert.DoesNotContain("evals:\n        condition", all.Replace("      evals:\r\n", "      evals:\n"));
    }

    [Fact]
    public void The_api_key_is_required_so_the_service_fails_early_without_it()
    {
        Assert.Matches(@"ANTHROPIC_API_KEY:\s*\$\{ANTHROPIC_API_KEY:\?[^}]+\}", Block());
    }

    [Fact]
    public void No_secret_is_written_in_the_service()
    {
        Assert.DoesNotMatch(LiteralKey(), Block());
        Assert.DoesNotContain("ports:", Block());
    }

    [Fact]
    public void The_evals_service_waits_for_a_healthy_gateway_and_writes_to_docs_resultados()
    {
        var block = Block();
        Assert.Matches(@"gateway:\s*\n\s*condition:\s*service_healthy", block);
        Assert.Contains("./docs/resultados:/results", block);
    }

    [Fact]
    public void The_provider_variables_come_from_the_same_env_as_the_gateway()
    {
        var evals = Block();
        var gateway = string.Join('\n', ComposeFile.Service("gateway"));
        foreach (var variable in new[] { "ORBITA_ECONOMICO_PROVIDER", "ORBITA_PREMIUM_PROVIDER", "ORBITA_ECONOMICO_MODEL", "ORBITA_PREMIUM_MODEL" })
        {
            Assert.Contains("${" + variable, evals);
            Assert.Contains("${" + variable, gateway);
        }
    }
}
