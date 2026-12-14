using System.Text.RegularExpressions;

namespace Orbita.Architecture.Tests;

/// <summary>Regras do compose para o painel de observabilidade (spec <c>observability</c>): lê o arquivo, sem Docker.</summary>
public partial class ComposeObservabilityTests
{
    [GeneratedRegex(@"^\s+- ""?\d")]
    private static partial Regex PortLine();

    [GeneratedRegex(@"depends_on:\n(?<body>(?:\s{6,}.*\n?)*)")]
    private static partial Regex DependsOnBlock();

    private static List<string> Service(string name) => ComposeFile.Service(name);

    [Fact]
    public void The_dashboard_publishes_only_the_ui_port_and_only_on_loopback()
    {
        var ports = Service("aspire-dashboard").Where(l => PortLine().IsMatch(l)).Select(l => l.Trim().TrimStart('-').Trim().Trim('"')).ToList();

        Assert.Single(ports);
        Assert.StartsWith("127.0.0.1:", ports[0]);
        Assert.EndsWith(":18888", ports[0]);
        Assert.DoesNotContain(ports, p => p.Contains("18889") || p.Contains("18890"));
    }

    [Fact]
    public void The_dashboard_image_has_a_fixed_version_and_anonymous_access_is_explicit()
    {
        var block = string.Join('\n', Service("aspire-dashboard"));

        Assert.Matches(@"image: mcr\.microsoft\.com/aspire/dashboard:\d+\.\d+\.\d+", block);
        Assert.DoesNotContain(":latest", block);
        Assert.Contains("ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS", block);
    }

    [Fact]
    public void The_gateway_sends_otlp_to_the_dashboard_but_does_not_depend_on_it()
    {
        var gateway = string.Join('\n', Service("gateway"));

        Assert.Contains("OTEL_EXPORTER_OTLP_ENDPOINT: http://aspire-dashboard:18889", gateway);
        var dependsOn = DependsOnBlock().Match(gateway).Groups["body"].Value;
        Assert.DoesNotContain("aspire-dashboard", dependsOn);
    }
}
