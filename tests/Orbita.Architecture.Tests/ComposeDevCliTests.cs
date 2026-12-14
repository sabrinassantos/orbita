using System.Text.RegularExpressions;

namespace Orbita.Architecture.Tests;

/// <summary>Regras do compose para a CLI Dev (spec <c>architecture-rules</c> e <c>dev-cli-access</c>): lê o arquivo, sem Docker.</summary>
public partial class ComposeDevCliTests
{
    [GeneratedRegex(@"sk-ant-[A-Za-z0-9_-]{8,}")]
    private static partial Regex LiteralKey();

    private static string Block() => string.Join('\n', ComposeFile.Service("dev-cli"));

    [Fact]
    public void The_dev_cli_is_opt_in_through_its_own_profile_and_nothing_depends_on_it()
    {
        Assert.Matches(@"profiles:\s*\[""dev-cli""\]", Block());
        var all = File.ReadAllText(Path.Combine(ComposeFile.RepoRoot(), "infra", "docker-compose.yml"));
        Assert.DoesNotMatch(@"depends_on:(\s*\n\s+[\w-]+:\s*\n\s+condition:\s*\w+)*\s*\n\s+dev-cli:", all);
        foreach (var service in new[] { "gateway", "tests", "evals", "migrate" })
            Assert.DoesNotContain("dev-cli", string.Join('\n', ComposeFile.Service(service)));
    }

    [Fact]
    public void The_dev_cli_waits_for_a_healthy_gateway_and_talks_to_it_over_the_compose_network()
    {
        var block = Block();
        Assert.Matches(@"gateway:\s*\n\s*condition:\s*service_healthy", block);
        Assert.Contains("ORBITA_GATEWAY_URL: http://gateway:8080", block);
    }

    [Fact]
    public void The_dev_cli_needs_no_key_publishes_no_port_and_mounts_the_repository_read_only()
    {
        var block = Block();
        Assert.DoesNotContain("ANTHROPIC_API_KEY", block);
        Assert.DoesNotContain("ports:", block);
        Assert.DoesNotMatch(LiteralKey(), block);
        Assert.Contains(".:/workspace:ro", block);
        Assert.Contains("working_dir: /workspace", block);
    }

    [Fact]
    public void The_dev_cli_image_has_git_and_trusts_the_mounted_workspace()
    {
        var dockerfile = File.ReadAllText(Path.Combine(ComposeFile.RepoRoot(), "infra", "Dockerfile.dev-cli"));
        Assert.Contains("install -y --no-install-recommends git", dockerfile);
        Assert.Contains("safe.directory /workspace", dockerfile);
        Assert.DoesNotContain("ANTHROPIC_API_KEY", dockerfile);
    }
}
