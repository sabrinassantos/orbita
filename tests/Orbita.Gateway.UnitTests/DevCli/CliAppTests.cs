using System.Net;
using System.Text.Json;
using Orbita.Dev.Cli;

namespace Orbita.Gateway.UnitTests.DevCli;

public class ReviewFlowTests
{
    [Fact]
    public async Task Review_prints_only_the_review_on_stdout_and_the_rest_on_stderr()
    {
        using var h = new CliHarness();

        var code = await h.Run("review", "--diff", "HEAD~1");

        Assert.Equal(0, code);
        Assert.Equal("Achado: falta validar o argumento.", h.Out.ToString().Trim());
        Assert.Contains("Agente 'code-review' (orbita-auto)", h.Err.ToString());
        Assert.Contains("Consumo do mês", h.Err.ToString());
        Assert.Equal([(".", "HEAD~1")], h.Git.Calls);
    }

    [Fact]
    public async Task The_request_has_the_diff_the_context_the_agent_instructions_and_no_streaming_or_sampling()
    {
        using var h = new CliHarness();
        var ctx = h.TempFile("Servico.cs", "class Servico { /* marcador-contexto */ }");

        await h.Run("review", "--diff", "HEAD~1", "--context", ctx);

        var body = Assert.Single(h.Gateway.MessageBodies);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Equal("orbita-auto", root.GetProperty("model").GetString());
        Assert.Contains("revisor de código", root.GetProperty("system").GetString());
        var text = root.GetProperty("messages")[0].GetProperty("content").ToString();
        Assert.Contains("+linha nova", text);
        Assert.Contains("marcador-contexto", text);
        Assert.True(text.IndexOf("=== DIFF ===", StringComparison.Ordinal) < text.IndexOf("=== ARQUIVO:", StringComparison.Ordinal));
        foreach (var forbidden in new[] { "stream", "temperature", "top_p", "top_k" })
            Assert.False(root.TryGetProperty(forbidden, out var v) && v.ValueKind != JsonValueKind.False && v.ValueKind != JsonValueKind.Null, forbidden);
        Assert.Contains("1 arquivo de contexto", h.Err.ToString());
    }

    [Fact]
    public async Task A_custom_agent_changes_the_alias_the_instructions_and_the_max_tokens()
    {
        using var h = new CliHarness();
        var agent = h.TempFile("curto.md", "name: curto\nmodel: orbita-economico\nmax_tokens: 123\n---\nResponda em uma linha.");

        await h.Run("review", "--diff", "HEAD", "--agent", agent);

        using var doc = JsonDocument.Parse(Assert.Single(h.Gateway.MessageBodies));
        Assert.Equal("orbita-economico", doc.RootElement.GetProperty("model").GetString());
        Assert.Equal("Responda em uma linha.", doc.RootElement.GetProperty("system").GetString());
        Assert.Equal(123, doc.RootElement.GetProperty("max_tokens").GetInt32());
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("missing-ref")]
    [InlineData("not-a-repo")]
    public async Task Git_problems_exit_1_without_calling_the_gateway(string problem)
    {
        using var h = new CliHarness();
        h.Git.Result = problem switch
        {
            "empty" => new(0, "  \n", ""),
            "missing-ref" => new(128, "", "fatal: bad revision 'xyz'"),
            _ => new(128, "", "fatal: not a git repository (or any of the parent directories): .git"),
        };

        var code = await h.Run("review", "--diff", "xyz");

        Assert.Equal(1, code);
        Assert.Empty(h.Gateway.Requests);
        Assert.Contains(problem switch { "empty" => "Não há alterações", "missing-ref" => "não encontrou a referência 'xyz'", _ => "não é um repositório" }, h.Err.ToString());
        Assert.Equal("", h.Out.ToString());
    }

    [Fact]
    public async Task Bad_context_agent_or_arguments_exit_1_without_any_request()
    {
        using var h = new CliHarness();
        var binary = h.TempFile("x.bin", [1, 0, 2]);
        var emptyAgent = h.TempFile("vazio.md", "model: orbita-auto\n---\n");

        Assert.Equal(1, await h.Run("review", "--diff", "HEAD", "--context", binary));
        Assert.Equal(1, await h.Run("review", "--diff", "HEAD", "--context", "nao-existe.cs"));
        Assert.Equal(1, await h.Run("review", "--diff", "HEAD", "--agent", emptyAgent));
        Assert.Equal(1, await h.Run("review"));
        Assert.Equal(1, await h.Run("usage", "--user", "carla"));

        Assert.Empty(h.Gateway.Requests);
        Assert.Empty(h.Git.Calls);
        Assert.Contains(binary, h.Err.ToString());
        Assert.Contains("vazio.md", h.Err.ToString());
    }

    [Fact]
    public async Task A_response_without_text_exits_2()
    {
        using var h = new CliHarness();
        h.Gateway.Answer = "";

        var code = await h.Run("review", "--diff", "HEAD");

        Assert.Equal(2, code);
        Assert.Contains("não devolveu texto", h.Err.ToString());
        Assert.Equal("", h.Out.ToString());
    }

    [Fact]
    public async Task A_dev_secret_in_the_diff_is_sent_as_it_is_because_masking_belongs_to_the_gateway()
    {
        using var h = new CliHarness();
        h.Git.Result = new(0, "+password=abc12345\n", "");

        await h.Run("review", "--diff", "HEAD");

        Assert.Contains("password=abc12345", Assert.Single(h.Gateway.MessageBodies));
    }

    [Fact]
    public async Task The_meter_failing_after_the_review_keeps_the_review_and_exits_0()
    {
        using var h = new CliHarness();
        h.Gateway.UsageStatus = HttpStatusCode.ServiceUnavailable;

        var code = await h.Run("review", "--diff", "HEAD");

        Assert.Equal(0, code);
        Assert.Contains("falta validar", h.Out.ToString());
        Assert.Contains("o medidor falhou", h.Err.ToString());
    }

    [Fact]
    public async Task The_meter_warns_near_the_limit_after_the_review()
    {
        using var h = new CliHarness();
        h.Gateway.UsageBody = FakeDevGateway.UsageJson.Replace("\"percent\":0}", "\"percent\":85}");

        await h.Run("review", "--diff", "HEAD");

        Assert.Contains("ATENÇÃO", h.Err.ToString());
        Assert.DoesNotContain("ATENÇÃO", h.Out.ToString());
    }
}

public class AccessTests
{
    [Fact]
    public async Task Ana_is_the_default_and_the_token_request_says_orbita_dev()
    {
        using var h = new CliHarness();

        Assert.Equal(0, await h.Run("usage"));

        var token = h.Gateway.Requests.Single(r => r.Path == "/dev/token");
        using var doc = JsonDocument.Parse(token.Body);
        Assert.Equal("a0000000-0000-4000-8000-000000000001", doc.RootElement.GetProperty("sub").GetString());
        Assert.Equal("vertice", doc.RootElement.GetProperty("tenant_id").GetString());
        Assert.Equal("orbita-dev", doc.RootElement.GetProperty("client_id").GetString());
        Assert.Equal("Bearer token-de-teste", h.Gateway.Requests.Single(r => r.Path == "/v1/usage").Auth);
    }

    [Fact]
    public async Task Bruno_is_acme()
    {
        using var h = new CliHarness();

        await h.Run("usage", "--user", "bruno");

        using var doc = JsonDocument.Parse(h.Gateway.Requests.Single(r => r.Path == "/dev/token").Body);
        Assert.Equal("acme", doc.RootElement.GetProperty("tenant_id").GetString());
    }

    [Fact]
    public async Task A_given_token_skips_dev_token_and_is_the_bearer()
    {
        using var h = new CliHarness();
        h.Env["ORBITA_TOKEN"] = "token-do-keycloak";

        await h.Run("usage");

        Assert.DoesNotContain(h.Gateway.Requests, r => r.Path == "/dev/token");
        Assert.Equal("Bearer token-do-keycloak", h.Gateway.Requests.Single(r => r.Path == "/v1/usage").Auth);
    }

    [Fact]
    public async Task Dev_token_unavailable_exits_3_and_suggests_orbita_token()
    {
        using var h = new CliHarness();
        h.Gateway.TokenStatus = HttpStatusCode.NotFound;

        Assert.Equal(3, await h.Run("usage"));
        Assert.Contains("ORBITA_TOKEN", h.Err.ToString());
    }

    [Fact]
    public async Task A_gateway_that_is_down_exits_3_naming_the_url()
    {
        using var h = new CliHarness();
        h.Gateway.Down = true;

        Assert.Equal(3, await h.Run("usage"));
        Assert.Contains("http://gateway.test", h.Err.ToString());
    }

    // O SDK da Anthropic lê ANTHROPIC_API_KEY do ambiente do PROCESSO por conta própria: o teste usa a variável de verdade.
    [Collection("process-environment")]
    public class ApiKeyTests
    {
        [Fact]
        public async Task The_api_key_of_the_process_environment_never_reaches_the_gateway()
        {
            const string secret = "sk-ant-segredo-que-nao-pode-sair";
            var before = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
            Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", secret);
            try
            {
                using var h = new CliHarness();

                Assert.Equal(0, await h.Run("review", "--diff", "HEAD"));

                Assert.Empty(h.Gateway.ApiKeyHeaders);
                Assert.DoesNotContain(h.Gateway.Requests, r => (r.Auth + r.Body).Contains(secret, StringComparison.Ordinal));
            }
            finally
            {
                Environment.SetEnvironmentVariable("ANTHROPIC_API_KEY", before);
            }
        }
    }

    [Fact]
    public async Task Usage_json_prints_the_gateway_json_untouched_and_the_text_form_prints_the_meter()
    {
        using var h = new CliHarness();

        await h.Run("usage", "--json");
        Assert.Equal(FakeDevGateway.UsageJson, h.Out.ToString().TrimEnd());

        var text = new CliHarness();
        await text.Run("usage");
        Assert.Contains("Cota", text.Out.ToString());
        Assert.Contains("limite US$ 5.00", text.Out.ToString());
    }

    [Fact]
    public async Task Repeated_usage_calls_are_all_plain_reads()
    {
        using var h = new CliHarness();

        for (var i = 0; i < 3; i++) Assert.Equal(0, await h.Run("usage"));

        Assert.DoesNotContain(h.Gateway.Requests, r => r.Path == "/v1/messages");
    }
}

public class RobustnessTests
{
    [Theory]
    [InlineData("não é json")]
    [InlineData("{}")]
    [InlineData("""{"access_token":""}""")]
    public async Task A_malformed_dev_token_answer_exits_3_without_a_stack_trace(string body)
    {
        using var h = new CliHarness();
        h.Gateway.TokenBody = body;

        Assert.Equal(3, await h.Run("usage"));
        Assert.DoesNotContain("Exception", h.Err.ToString());
        Assert.DoesNotContain(h.Gateway.Requests, r => r.Path == "/v1/usage");
    }

    [Theory]
    [InlineData("isto-nao-e-url")]
    [InlineData("ftp://gateway.test")]
    public async Task An_invalid_gateway_url_exits_3_naming_it(string url)
    {
        using var h = new CliHarness();
        h.Env["ORBITA_GATEWAY_URL"] = url;

        Assert.Equal(3, await h.Run("usage"));
        Assert.Contains(url, h.Err.ToString());
        Assert.Empty(h.Gateway.Requests);
    }

    [Fact]
    public async Task A_review_with_the_gateway_down_exits_3_and_never_prints_the_diff()
    {
        using var h = new CliHarness();
        h.Gateway.Down = true;

        Assert.Equal(3, await h.Run("review", "--diff", "HEAD"));
        Assert.Contains("http://gateway.test", h.Err.ToString());
        Assert.DoesNotContain("linha nova", h.Err.ToString() + h.Out);
    }

    [Fact]
    public async Task A_missing_repo_folder_exits_1_without_calling_git_or_the_gateway()
    {
        using var h = new CliHarness();

        Assert.Equal(1, await h.Run("review", "--repo", "pasta-que-nao-existe-xyz", "--diff", "HEAD"));
        Assert.Contains("pasta-que-nao-existe-xyz", h.Err.ToString());
        Assert.Empty(h.Git.Calls);
        Assert.Empty(h.Gateway.Requests);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("não é json")]
    [InlineData("""{"period":{"start":"x","end":"y"},"quota":{"spent_usd":"abc","reserved_usd":0,"limit_usd":1,"percent":0},"team_cap":{}}""")]
    public async Task A_meter_in_an_unexpected_format_keeps_the_review_and_exits_0_but_fails_the_usage_command(string usage)
    {
        using var h = new CliHarness();
        h.Gateway.UsageBody = usage;

        Assert.Equal(0, await h.Run("review", "--diff", "HEAD"));
        Assert.Contains("falta validar", h.Out.ToString());
        Assert.Contains("o medidor falhou", h.Err.ToString());

        using var u = new CliHarness();
        u.Gateway.UsageBody = usage;
        Assert.Equal(3, await u.Run("usage"));
        Assert.Contains("formato inesperado", u.Err.ToString());
    }

    [Fact]
    public async Task Two_context_files_are_summarised_before_the_request_is_sent()
    {
        using var h = new CliHarness();
        var a = h.TempFile("A.cs", "class A { }");
        var b = h.TempFile("B.cs", "class B { }");

        await h.Run("review", "--diff", "HEAD", "--context", a, "--context", b);

        Assert.Contains("2 arquivos de contexto, 22 caracteres", h.Err.ToString());
    }
}

public class RefusalTests
{
    [Theory]
    [InlineData(429, "budget_exceeded", "orçamento")]
    [InlineData(429, "rate_limited", "Muitos Pedidos")]
    [InlineData(429, "concurrency_limit_exceeded", "em andamento")]
    [InlineData(400, "context_too_large", "--context")]
    [InlineData(403, "alias_not_allowed", "Plano")]
    [InlineData(403, "user_not_provisioned", "cadastrado")]
    [InlineData(429, "provider_rate_limited", "limitando")]
    [InlineData(502, "provider_error", "falhou")]
    [InlineData(504, "provider_timeout", "a tempo")]
    [InlineData(503, "audit_unavailable", "auditoria")]
    [InlineData(401, "unauthenticated", "Token")]
    public async Task Each_known_code_exits_2_with_its_own_message_and_the_request_id(int status, string code, string mention)
    {
        using var h = new CliHarness();
        h.Gateway.Refuse = (status, code, null, null);

        var exit = await h.Run("review", "--diff", "HEAD");

        Assert.Equal(2, exit);
        Assert.Contains(mention, h.Err.ToString());
        Assert.Contains("req_42", h.Err.ToString());
        Assert.Equal("", h.Out.ToString());
    }

    [Fact]
    public void Every_code_of_the_spec_has_a_message()
    {
        string[] spec = ["budget_exceeded", "rate_limited", "concurrency_limit_exceeded", "context_too_large", "alias_not_allowed", "user_not_provisioned",
                         "provider_rate_limited", "provider_error", "provider_timeout", "audit_unavailable", "unauthenticated"];

        Assert.All(spec, c => Assert.True(GatewayErrors.IsKnown(c), c));
        Assert.Equal(spec.Length, spec.Select(c => GatewayErrors.Describe(new GatewayRefusedException(c, "r", 400))).Distinct().Count());
    }

    [Fact]
    public async Task The_retry_after_of_a_rate_limit_is_shown()
    {
        using var h = new CliHarness();
        h.Gateway.Refuse = (429, "rate_limited", "40", null);

        Assert.Equal(2, await h.Run("review", "--diff", "HEAD"));
        Assert.Contains("Espere 40 s", h.Err.ToString());
    }

    [Fact]
    public async Task An_unknown_code_shows_the_code_and_the_request_id_only()
    {
        using var h = new CliHarness();
        h.Gateway.Refuse = (418, "codigo_novo", null, null);

        Assert.Equal(2, await h.Run("review", "--diff", "HEAD"));
        Assert.Contains("418 codigo_novo", h.Err.ToString());
        Assert.Contains("req_42", h.Err.ToString());
    }

    [Fact]
    public async Task Content_never_leaks_into_stdout_or_stderr_even_when_the_error_body_echoes_it()
    {
        using var h = new CliHarness();
        const string diffMarker = "MARCADOR-DIFF-UNICO-7f3a";
        const string fileMarker = "MARCADOR-ARQUIVO-UNICO-9c1b";
        h.Git.Result = new(0, $"+{diffMarker}\n", "");
        var ctx = h.TempFile("c.cs", $"// {fileMarker}");
        h.Gateway.Refuse = (400, "invalid_request", null, $"{diffMarker} {fileMarker}");

        var exit = await h.Run("review", "--diff", "HEAD", "--context", ctx);

        Assert.Equal(2, exit);
        var everything = h.Out + h.Err.ToString();
        Assert.DoesNotContain(diffMarker, everything);
        Assert.DoesNotContain(fileMarker, everything);
    }
}
