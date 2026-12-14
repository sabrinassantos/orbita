using Orbita.Dev.Cli;

namespace Orbita.Gateway.UnitTests.DevCli;

public class ArgsTests
{
    [Fact]
    public void Review_collects_diff_repeated_context_and_defaults_to_ana()
    {
        var o = CliOptions.Parse(["review", "--diff", "HEAD~1", "--context", "a.cs", "--context", "b.cs"]);

        Assert.Equal("HEAD~1", o.Diff);
        Assert.Equal(["a.cs", "b.cs"], o.Contexts);
        Assert.Equal("ana", o.User.Name);
        Assert.Equal("vertice", o.User.Tenant);
        Assert.Equal(".", o.Repo);
    }

    [Fact]
    public void Bruno_is_the_acme_user_with_the_seed_sub()
    {
        var o = CliOptions.Parse(["usage", "--user", "bruno"]);

        Assert.Equal("acme", o.User.Tenant);
        Assert.Equal("b0000000-0000-4000-8000-000000000002", o.User.Sub);
    }

    [Theory]
    [InlineData("review")]                                  // sem --diff
    [InlineData("review", "--diff")]                        // sem valor
    [InlineData("review", "--diff", "--context", "a.cs")]   // valor é outra opção
    [InlineData("review", "--diff", "-p")]                  // referência que viraria opção do git
    [InlineData("review", "--diff", "HEAD", "--nope")]      // opção desconhecida
    [InlineData("usage", "--diff", "HEAD")]                 // opção de outro comando
    [InlineData("usage", "--repo", "/x")]                   // --repo só vale para review
    [InlineData("review", "--diff", "HEAD", "--json")]      // --json só vale para usage
    [InlineData("review", "--diff", "HEAD", "--user", "carla")]
    [InlineData("deploy")]
    public void Invalid_input_is_refused(params string[] args) =>
        Assert.Throws<InputException>(() => CliOptions.Parse(args));

    [Fact]
    public void Unknown_user_lists_the_accepted_values()
    {
        var ex = Assert.Throws<InputException>(() => CliOptions.Parse(["usage", "--user", "carla"]));

        Assert.Contains("ana", ex.Message);
        Assert.Contains("bruno", ex.Message);
    }
}

public class AgentDefinitionTests
{
    private const string Valid = "name: meu\nmodel: orbita-economico\nmax_tokens: 500\n---\nSeja breve.\nSegunda linha.";

    [Fact]
    public void The_default_agent_file_loads_and_uses_the_automatic_route()
    {
        var agent = AgentDefinition.Load(AgentDefinition.DefaultPath());

        Assert.Equal("orbita-auto", agent.Model);
        Assert.Equal("code-review", agent.Name);
        Assert.True(agent.MaxTokens > 0);
        Assert.Contains("não invente", agent.Instructions, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_valid_file_is_parsed_with_crlf_comments_and_blank_lines()
    {
        var agent = AgentDefinition.Parse("# comentário\r\n\r\nname: meu\r\nmodel: orbita-economico\r\nmax_tokens: 500\r\n---\r\nSeja breve.\r\nSegunda linha.", "a.md");

        Assert.Equal(new AgentDefinition("meu", "orbita-economico", 500, "Seja breve.\nSegunda linha."), agent);
    }

    [Fact]
    public void Max_tokens_has_a_default()
    {
        Assert.Equal(AgentDefinition.DefaultMaxTokens, AgentDefinition.Parse("model: orbita-auto\n---\ntexto", "a.md").MaxTokens);
    }

    [Theory]
    [InlineData("model: orbita-auto\n---\n   \n", "instruções")]
    [InlineData("model: orbita-auto\n", "instruções")]                      // sem a linha ---
    [InlineData("name: x\n---\ntexto", "model")]
    [InlineData("model: \n---\ntexto", "model")]
    [InlineData("model: orbita-auto\nmax_tokens: abc\n---\ntexto", "max_tokens")]
    [InlineData("model: orbita-auto\nmax_tokens: 0\n---\ntexto", "max_tokens")]
    [InlineData("model: orbita-auto\nmax_tokens: -5\n---\ntexto", "max_tokens")]
    [InlineData("model: orbita-auto\nmax_tokens: 2.5\n---\ntexto", "max_tokens")]
    [InlineData("model: a\nmodel: b\n---\ntexto", "repetido")]
    [InlineData("model: a\ntemperature: 0\n---\ntexto", "temperature")]
    [InlineData("isto não é chave valor\n---\ntexto", "inválida")]
    public void An_invalid_file_is_refused_naming_the_file_and_the_problem(string text, string mention)
    {
        var ex = Assert.Throws<InputException>(() => AgentDefinition.Parse(text, "agente-x.md"));

        Assert.Contains("agente-x.md", ex.Message);
        Assert.Contains(mention, ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_missing_file_is_refused_naming_the_path()
    {
        var ex = Assert.Throws<InputException>(() => AgentDefinition.Load("nao-existe-agente.md"));

        Assert.Contains("nao-existe-agente.md", ex.Message);
    }

    [Fact]
    public void The_documented_example_in_the_agents_readme_is_a_valid_agent()
    {
        // O exemplo do README (bloco entre ```agent e ```) é lido pelo mesmo analisador: documentação que não envelhece sozinha.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Orbita.sln"))) dir = dir.Parent;
        var readme = File.ReadAllText(Path.Combine(dir!.FullName, "agents", "definitions", "README.md")).Replace("\r\n", "\n");
        var start = readme.IndexOf("```agent\n", StringComparison.Ordinal) + "```agent\n".Length;
        var example = readme[start..readme.IndexOf("\n```", start, StringComparison.Ordinal)];

        var agent = AgentDefinition.Parse(example, "README.md");

        Assert.NotEmpty(agent.Instructions);
        Assert.NotEmpty(agent.Model);
    }
}
