using System.Net.Http.Json;
using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>O Provedor (Simulated) só vê tokens; a resposta volta com os dados originais.</summary>
public class MaskingTests
{
    private static string Cpf(int seed) => AuditSamples.Cpf(seed);

    [Fact]
    public async Task The_provider_only_sees_tokens_for_cpf_and_email_in_system_and_messages()
    {
        using var f = new GatewayFactory();
        var cpf = Cpf(11);
        var body = new
        {
            model = "orbita-economico", max_tokens = 256,
            system = "Contato do gestor: gestor@example.com",
            messages = new[] { new { role = "user", content = $"Resuma: Maria (CPF {cpf}, maria@example.com) aprovou." } },
        };

        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(body);

        Assert.Equal(200, r.Status);
        Assert.Equal(["Contato do gestor: [EMAIL_1]", "Resuma: Maria (CPF [CPF_1], [EMAIL_2]) aprovou."], f.Simulated.LastTexts);
        Assert.DoesNotContain(f.Simulated.LastTexts, t => t.Contains(cpf) || t.Contains("@example.com"));
    }

    [Fact]
    public async Task The_response_comes_back_with_the_original_values()
    {
        using var f = new GatewayFactory();
        var cpf = Cpf(12);

        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: $"CPF {cpf} e e-mail ana@example.com"));

        Assert.Equal(200, r.Status);
        var text = r.Body.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.Contains(cpf, text);
        Assert.Contains("ana@example.com", text);
        Assert.DoesNotContain("[CPF_1]", text);
    }

    [Fact]
    public async Task Two_requests_never_share_the_token_map()
    {
        using var f = new GatewayFactory();
        var a = Cpf(21);
        var b = Cpf(22);

        await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: $"CPF {a}"));
        var second = await f.ClientWith(f.Issuer.Bruno()).PostMessages(ApiHelpers.Message(text: $"CPF {b}"));

        var text = second.Body.GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.Contains(b, text);
        Assert.DoesNotContain(a, text);
    }

    [Fact]
    public async Task Cpf_is_masked_even_when_the_digits_are_invalid_if_formatted_but_not_if_digits_only_and_invalid()
    {
        using var f = new GatewayFactory();

        await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: "123.456.789-00 e 12345678900 e " + Cpf(31).Replace(".", "").Replace("-", "")));

        Assert.Equal(["[CPF_1] e 12345678900 e [CPF_2]"], f.Simulated.LastTexts);
    }

    [Fact]
    public async Task Secrets_are_masked_in_a_diff_when_the_flag_is_on()
    {
        using var f = new GatewayFactory();
        var diff = "+ key = AKIAIOSFODNN7EXAMPLE\n+ api = sk-abcdefghijklmnopqrstuvwx\n+ password=hunter2\n+ -----BEGIN PRIVATE KEY-----\n+ MIIsegredo\n+ -----END PRIVATE KEY-----";

        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: diff));

        Assert.Equal(200, r.Status);
        var seen = Assert.Single(f.Simulated.LastTexts);
        Assert.Equal("+ key = [AWS_KEY_1]\n+ api = [API_KEY_1]\n+ password=[PASSWORD_1]\n+ [PRIVATE_KEY_1]", seen);
    }

    [Fact]
    public async Task The_request_log_has_only_counts_never_values()
    {
        using var f = new GatewayFactory();
        var cpf1 = Cpf(41);
        var cpf2 = Cpf(42);
        var text = $"{cpf1} {cpf2} fulano.secreto@example.com";

        var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: text));

        var line = Assert.Single(f.Logs.Lines, l => l.Contains(r.Header("x-orbita-request-id")!) && l.Contains("pedido request_id"));
        Assert.Contains("masked_cpf=2", line);
        Assert.Contains("masked_email=1", line);
        Assert.All(f.Logs.Lines, l =>
        {
            Assert.DoesNotContain(cpf1, l);
            Assert.DoesNotContain(cpf2, l);
            Assert.DoesNotContain("fulano.secreto", l);
        });
    }
}

/// <summary>Variável de ambiente é estado do processo: roda na coleção sem paralelismo.</summary>
[Collection("ProcessEnvironment")]
public class SecretMaskingFlagTests
{
    [Fact]
    public async Task With_the_flag_off_secrets_pass_but_cpf_and_email_are_still_masked()
    {
        const string variable = "FeatureManagement__SecretMasking";
        var previous = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, "false");
        try
        {
            using var f = new GatewayFactory();
            var cpf = AuditSamples.Cpf(51);

            var r = await f.ClientWith(f.Issuer.Ana()).PostMessages(ApiHelpers.Message(text: $"password=hunter2 {cpf} ana@example.com"));

            Assert.Equal(200, r.Status);
            Assert.Equal(["password=hunter2 [CPF_1] [EMAIL_1]"], f.Simulated.LastTexts);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
        }
    }
}
