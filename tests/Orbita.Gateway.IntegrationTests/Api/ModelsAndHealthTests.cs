using Orbita.Gateway.IntegrationTests.Support;

namespace Orbita.Gateway.IntegrationTests.Api;

public class ModelsAndHealthTests
{
    private const string DeadDb = "Host=127.0.0.1;Port=1;Database=orbita;Username=x;Password=x;Timeout=1;Command Timeout=1";

    [Fact]
    public async Task Models_basic_plan_lists_auto_and_economic_in_anthropic_format()
    {
        using var factory = new GatewayFactory();
        var r = await factory.ClientWith(factory.Issuer.Ana()).GetModels();

        Assert.Equal(200, r.Status);
        Assert.Equal(["orbita-auto", "orbita-economico"], r.ModelIds());
        var first = r.Body.GetProperty("data")[0];
        Assert.Equal("model", first.GetProperty("type").GetString());
        Assert.False(r.Body.GetProperty("has_more").GetBoolean());
    }

    [Fact]
    public async Task Models_premium_plan_lists_auto_economic_and_premium()
    {
        using var factory = new GatewayFactory();
        var r = await factory.ClientWith(factory.Issuer.Bruno()).GetModels();
        Assert.Equal(["orbita-auto", "orbita-economico", "orbita-premium"], r.ModelIds());
    }

    [Fact]
    public async Task Models_without_token_is_401()
    {
        using var factory = new GatewayFactory();
        Assert.Equal(401, (await factory.CreateClient().GetModels()).Status);
    }

    [Fact]
    public async Task Live_is_200_even_when_the_database_is_down()
    {
        using var factory = new GatewayFactory(appConnectionString: DeadDb);
        var response = await factory.CreateClient().GetAsync("/health/live");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ready_is_200_with_the_database_up()
    {
        using var factory = new GatewayFactory();
        var response = await factory.CreateClient().GetAsync("/health/ready");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ready_is_503_without_connection_details_when_the_database_is_down()
    {
        using var factory = new GatewayFactory(appConnectionString: DeadDb);
        var response = await factory.CreateClient().GetAsync("/health/ready");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("127.0.0.1", body);
        Assert.DoesNotContain("Host", body);
    }

    [Fact]
    public async Task Ready_logs_the_stable_sqlstate_but_never_the_password_or_connection_details()
    {
        // Senha errada: o Postgres responde 28P01. O aviso diz o código, sem expor a senha nem o endereço.
        var wrong = new Npgsql.NpgsqlConnectionStringBuilder(TestDb.AppConnectionString) { Password = "senha-errada-de-teste" }.ConnectionString;
        using var factory = new GatewayFactory(appConnectionString: wrong);

        var response = await factory.CreateClient().GetAsync("/health/ready");

        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var line = Assert.Single(factory.Logs.Lines, l => l.Contains("ready indisponível"));
        Assert.Contains("PostgresException sqlstate=28P01", line);
        Assert.DoesNotContain("senha-errada-de-teste", line);
    }

    [Fact]
    public async Task Environment_variable_overrides_the_configuration_file()
    {
        // O arquivo não mapeia 'claude-code' (Frente nula); a variável de ambiente vence e o mapeia para Dev.
        const string name = "Auth__FrontByAzp__claude-code";
        var previous = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, "Dev");
        try
        {
            using var factory = new GatewayFactory();
            var r = await factory.ClientWith(factory.Issuer.Ana("claude-code")).PostMessages(ApiHelpers.Message());

            Assert.Equal(200, r.Status);
            Assert.Contains(factory.Logs.Lines, l => l.Contains("frente=Dev"));
        }
        finally { Environment.SetEnvironmentVariable(name, previous); }
    }
}
