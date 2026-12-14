using System.Reflection;
using System.Xml.Linq;
using NetArchTest.Rules;
using Orbita.Providers.Anthropic;
using Orbita.Providers.Simulated;

namespace Orbita.Architecture.Tests;

/// <summary>
/// Regras de dependência entre projetos (spec <c>architecture-rules</c>): adaptadores só conhecem o <c>Core</c> e
/// o runner dos evals fala com o Gateway só por HTTP. A regra do Core (sem provedor, EF Core e Npgsql) está em <see cref="CoreDependencyTests"/>.
/// </summary>
public class ProjectDependencyTests
{
    private static readonly Assembly Anthropic = typeof(AnthropicServiceCollectionExtensions).Assembly;
    private static readonly Assembly Simulated = typeof(SimulatedChatClient).Assembly;

    private static readonly string[] AdapterForbidden = ["Orbita.Providers.Anthropic", "Orbita.Providers.Simulated", "Orbita.Gateway.Data", "Orbita.Gateway.Api", "Orbita.Evals"];

    private static IEnumerable<string> Forbidden(Assembly own) =>
        AdapterForbidden.Where(f => !own.GetName().Name!.StartsWith(f, StringComparison.Ordinal));

    [Fact]
    public void The_anthropic_adapter_does_not_depend_on_the_other_adapter_data_or_api()
    {
        var result = Types.InAssembly(Anthropic).ShouldNot().HaveDependencyOnAny(Forbidden(Anthropic).ToArray()).GetResult();

        Assert.True(result.IsSuccessful, "Tipos do adaptador Anthropic com dependência proibida: " + string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void The_simulated_adapter_does_not_depend_on_the_other_adapter_data_or_api()
    {
        var result = Types.InAssembly(Simulated).ShouldNot().HaveDependencyOnAny(Forbidden(Simulated).ToArray()).GetResult();

        Assert.True(result.IsSuccessful, "Tipos do adaptador Simulated com dependência proibida: " + string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void The_adapter_rule_does_catch_a_cross_adapter_dependency()
    {
        // Controle positivo com a mesma lista da regra: esta classe de teste usa um tipo do adaptador Anthropic,
        // então a regra do Simulated (que proíbe o Anthropic) tem de acusá-la.
        var result = Types.InAssembly(typeof(ProjectDependencyTests).Assembly)
            .That().HaveName(nameof(ProjectDependencyTests))
            .ShouldNot().HaveDependencyOnAny(Forbidden(Simulated).ToArray()).GetResult();

        Assert.False(result.IsSuccessful);
    }

    // ---- referências de projeto (.csproj) ----

    /// <summary>Nomes dos projetos referenciados por um <c>.csproj</c>.</summary>
    public static IReadOnlyList<string> ProjectReferences(string csprojXml) =>
        XDocument.Parse(csprojXml).Descendants("ProjectReference")
            .Select(r => Path.GetFileNameWithoutExtension((r.Attribute("Include")?.Value ?? "").Replace('\\', '/')))
            .ToList();

    private static IEnumerable<(string Project, IReadOnlyList<string> References)> Projects(string folder) =>
        Directory.GetFiles(Path.Combine(ComposeFile.RepoRoot(), folder), "*.csproj", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(f => (Path.GetFileNameWithoutExtension(f), ProjectReferences(File.ReadAllText(f))));

    /// <summary>Referências além do <c>Core</c> num projeto de adaptador (<c>Orbita.Providers.*</c>).</summary>
    public static IReadOnlyList<string> AdapterViolations(string project, IReadOnlyList<string> references) =>
        project.StartsWith("Orbita.Providers.", StringComparison.Ordinal)
            ? references.Where(r => r != "Orbita.Gateway.Core").Select(r => $"{project} -> {r}").ToList()
            : [];

    [Fact]
    public void The_adapter_projects_reference_only_core()
    {
        var bad = Projects("src").SelectMany(p => AdapterViolations(p.Project, p.References)).ToList();

        Assert.True(bad.Count == 0, "Adaptadores com referência além do Core: " + string.Join(", ", bad));
    }

    public static bool ReferencesEvals(IReadOnlyList<string> references) => references.Contains("Orbita.Evals");

    [Fact]
    public void Nothing_in_src_references_the_evals_runner()
    {
        var bad = Projects("src").Where(p => ReferencesEvals(p.References)).Select(p => p.Project).ToList();

        Assert.True(bad.Count == 0, "Projetos de src/ que referenciam Orbita.Evals: " + string.Join(", ", bad));
    }

    [Fact]
    public void The_evals_runner_references_no_gateway_project()
    {
        var evals = Projects("evals").Where(p => p.Project == "Orbita.Evals").ToList();

        Assert.Single(evals);
        Assert.True(evals[0].References.Count == 0, "Orbita.Evals referencia: " + string.Join(", ", evals[0].References));
    }

    public static bool ReferencesDevCli(IReadOnlyList<string> references) => references.Contains("Orbita.Dev.Cli");

    [Fact]
    public void Nothing_in_src_references_the_dev_cli()
    {
        var bad = Projects("src").Where(p => ReferencesDevCli(p.References)).Select(p => p.Project).ToList();

        Assert.True(bad.Count == 0, "Projetos de src/ que referenciam Orbita.Dev.Cli: " + string.Join(", ", bad));
    }

    [Fact]
    public void The_dev_cli_references_no_other_project()
    {
        var cli = Projects("agents").Where(p => p.Project == "Orbita.Dev.Cli").ToList();

        Assert.Single(cli);
        Assert.True(cli[0].References.Count == 0, "Orbita.Dev.Cli referencia: " + string.Join(", ", cli[0].References));
    }

    [Fact]
    public void The_dev_cli_rules_do_catch_forbidden_references()
    {
        var apiToCli = ProjectReferences("""<Project><ItemGroup><ProjectReference Include="..\..\agents\Orbita.Dev.Cli\Orbita.Dev.Cli.csproj" /></ItemGroup></Project>""");
        var cliToCore = ProjectReferences("""<Project><ItemGroup><ProjectReference Include="..\..\src\Orbita.Gateway.Core\Orbita.Gateway.Core.csproj" /></ItemGroup></Project>""");

        Assert.True(ReferencesDevCli(apiToCli));
        Assert.NotEmpty(cliToCore); // a CLI só pode ter lista vazia: a regra acima falha com esta referência
    }

    [Fact]
    public void The_csproj_rules_do_catch_forbidden_references()
    {
        var simulatedToAnthropic = ProjectReferences("""<Project><ItemGroup><ProjectReference Include="..\Orbita.Providers.Anthropic\Orbita.Providers.Anthropic.csproj" /></ItemGroup></Project>""");
        var apiToEvals = ProjectReferences("""<Project><ItemGroup><ProjectReference Include="..\..\evals\Orbita.Evals\Orbita.Evals.csproj" /></ItemGroup></Project>""");
        var evalsToCore = ProjectReferences("""<Project><ItemGroup><ProjectReference Include="..\..\src\Orbita.Gateway.Core\Orbita.Gateway.Core.csproj" /></ItemGroup></Project>""");

        Assert.Equal(["Orbita.Providers.Simulated -> Orbita.Providers.Anthropic"], AdapterViolations("Orbita.Providers.Simulated", simulatedToAnthropic));
        Assert.Empty(AdapterViolations("Orbita.Providers.Simulated", ["Orbita.Gateway.Core"]));
        Assert.True(ReferencesEvals(apiToEvals));
        Assert.NotEmpty(evalsToCore); // o runner só pode ter lista vazia: a regra acima falha com esta referência
    }
}
