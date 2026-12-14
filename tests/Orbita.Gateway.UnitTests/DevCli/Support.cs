using System.Net;
using System.Text;
using Orbita.Dev.Cli;

namespace Orbita.Gateway.UnitTests.DevCli;

/// <summary>Gateway de mentira no formato da Anthropic para a CLI Dev: sem rede, sem banco e sem host.</summary>
public sealed class FakeDevGateway : HttpMessageHandler
{
    public const string UsageJson = """
        {"period":{"start":"2026-12-01T00:00:00Z","end":"2027-01-01T00:00:00Z"},
         "quota":{"spent_usd":0.0010,"reserved_usd":0,"limit_usd":5.00,"percent":0},
         "team_cap":{"spent_usd":0.0020,"reserved_usd":0,"limit_usd":50.00,"percent":0}}
        """;

    public List<(string Method, string Path, string Body, string? Auth)> Requests { get; } = [];
    public string Answer { get; set; } = "Achado: falta validar o argumento.";
    public string UsageBody { get; set; } = UsageJson;
    public HttpStatusCode UsageStatus { get; set; } = HttpStatusCode.OK;
    public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;
    public bool Down { get; set; }
    public string? TokenBody { get; set; }
    public List<string> ApiKeyHeaders { get; } = [];

    /// <summary>Se definido, `/v1/messages` recusa com este status e código (o corpo pode ecoar texto, como um erro real poderia).</summary>
    public (int Status, string Code, string? RetryAfter, string? Echo)? Refuse { get; set; }

    public IEnumerable<string> MessageBodies => Requests.Where(r => r.Path == "/v1/messages").Select(r => r.Body);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Down) throw new HttpRequestException("conexão recusada");
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        var path = request.RequestUri!.AbsolutePath;
        Requests.Add((request.Method.Method, path, body, request.Headers.Authorization?.ToString()));
        if (request.Headers.TryGetValues("x-api-key", out var keys)) ApiKeyHeaders.AddRange(keys);

        switch (path)
        {
            case "/dev/token":
                return TokenStatus == HttpStatusCode.OK
                    ? Json(HttpStatusCode.OK, TokenBody ?? """{"access_token":"token-de-teste","token_type":"Bearer","expires_in":3600}""")
                    : Json(TokenStatus, "{}");
            case "/v1/usage":
                return Json(UsageStatus, UsageStatus == HttpStatusCode.OK ? UsageBody : """{"type":"error","error":{"type":"api_error","code":"audit_unavailable","message":"x"},"request_id":"req_usage"}""");
            case "/v1/messages":
                if (Refuse is { } r)
                {
                    var res = Json((HttpStatusCode)r.Status, $$"""{"type":"error","error":{"type":"api_error","code":"{{r.Code}}","message":"{{r.Echo ?? "recusado"}}"},"request_id":"req_42"}""");
                    if (r.RetryAfter is not null) res.Headers.TryAddWithoutValidation("retry-after", r.RetryAfter);
                    return res;
                }
                return Json(HttpStatusCode.OK, System.Text.Json.JsonSerializer.Serialize(new
                {
                    id = "msg_1", type = "message", role = "assistant", model = "orbita-economico",
                    content = string.IsNullOrEmpty(Answer) ? Array.Empty<object>() : new object[] { new { type = "text", text = Answer } },
                    stop_reason = "end_turn", stop_sequence = (string?)null, usage = new { input_tokens = 10, output_tokens = 5 },
                }));
            default:
                return Json(HttpStatusCode.NotFound, "{}");
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

public sealed class FakeGit : IGit
{
    public GitResult Result { get; set; } = new(0, "diff --git a/A.cs b/A.cs\n+linha nova\n", "");
    public List<(string Repo, string Ref)> Calls { get; } = [];

    public Task<GitResult> DiffAsync(string repo, string reference, CancellationToken ct = default)
    {
        Calls.Add((repo, reference));
        return Task.FromResult(Result);
    }
}

/// <summary>A CLI inteira com tudo falso por fora: saídas em memória, ambiente em dicionário.</summary>
public sealed class CliHarness : IDisposable
{
    public FakeDevGateway Gateway { get; } = new();
    public FakeGit Git { get; } = new();
    public StringWriter Out { get; } = new();
    public StringWriter Err { get; } = new();
    public Dictionary<string, string?> Env { get; } = new() { ["ORBITA_GATEWAY_URL"] = "http://gateway.test" };
    private readonly List<string> _temp = [];

    public Task<int> Run(params string[] args) =>
        new CliApp(Gateway, TimeSpan.FromSeconds(10), Git, Out, Err, name => Env.GetValueOrDefault(name)).RunAsync(args);

    /// <summary>Arquivo temporário com o conteúdo dado (em pasta própria).</summary>
    public string TempFile(string name, byte[] content)
    {
        var dir = Path.Combine(Path.GetTempPath(), "orbita-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _temp.Add(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, content);
        return path;
    }

    public string TempFile(string name, string text) => TempFile(name, System.Text.Encoding.UTF8.GetBytes(text));

    public void Dispose() { foreach (var d in _temp) if (Directory.Exists(d)) Directory.Delete(d, true); }
}
