using System.Net;
using System.Text;
using System.Text.Json;
using Orbita.Evals;

namespace Orbita.Gateway.UnitTests.Evals;

/// <summary>Gateway de mentira em <see cref="HttpMessageHandler"/>: responde no formato da Anthropic, sem rede, sem banco e sem host.</summary>
public sealed class FakeGateway : HttpMessageHandler
{
    public List<(string Method, string Path, string Body)> Requests { get; } = [];
    public string[] Models { get; set; } = ["orbita-auto", "orbita-economico", "orbita-premium"];
    public Func<string, string> AnswerFor { get; set; } = _ => "resposta do modelo";
    public Func<string, string> VerdictFor { get; set; } = _ => """{"score":5,"justification":"cumpre a rubrica"}""";
    public decimal SpentPerMessage { get; set; } = 0.01m;

    /// <summary>A partir da chamada N (1 = primeira) de <c>/v1/messages</c> responde <c>429 budget_exceeded</c>.</summary>
    public int BudgetExceededFromCall { get; set; } = int.MaxValue;

    /// <summary>Chamadas de <c>/v1/messages</c> (1 = primeira) que respondem 500.</summary>
    public HashSet<int> ServerErrorOnCalls { get; } = [];

    /// <summary>Chamadas de <c>/v1/messages</c> (1 = primeira) que respondem <c>429 rate_limited</c> (o limite de vazão do Gateway).</summary>
    public HashSet<int> RateLimitedOnCalls { get; } = [];

    /// <summary>Se definido, as respostas do juiz chegam com este <c>stop_reason</c> (por exemplo, <c>max_tokens</c>).</summary>
    public string? JudgeStopReason { get; set; }

    public bool Ready { get; set; } = true;
    public int MessageCalls { get; private set; }
    public decimal Spent { get; private set; }

    public IEnumerable<string> MessageBodies => Requests.Where(r => r.Path == "/v1/messages").Select(r => r.Body);
    public static bool IsJudgeBody(string body) => body.Contains("avaliador rigoroso", StringComparison.Ordinal);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        var path = request.RequestUri!.AbsolutePath;
        Requests.Add((request.Method.Method, path, body));

        return path switch
        {
            "/health/ready" => Ready ? Json(HttpStatusCode.OK, """{"status":"ok"}""") : Json(HttpStatusCode.ServiceUnavailable, "{}"),
            "/dev/token" => Json(HttpStatusCode.OK, """{"access_token":"token-de-teste","token_type":"Bearer","expires_in":3600}"""),
            "/v1/models" => Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { data = Models.Select(m => new { id = m }) })),
            "/v1/usage" => Json(HttpStatusCode.OK, JsonSerializer.Serialize(new { team_cap = new { spent_usd = Spent } })),
            "/v1/messages" => Message(body),
            _ => Json(HttpStatusCode.NotFound, "{}"),
        };
    }

    private HttpResponseMessage Message(string body)
    {
        MessageCalls++;
        if (MessageCalls >= BudgetExceededFromCall)
            return Json((HttpStatusCode)429, """{"type":"error","error":{"type":"rate_limit_error","code":"budget_exceeded","message":"sem orçamento"},"request_id":"req_1"}""");
        if (RateLimitedOnCalls.Contains(MessageCalls))
            return Json((HttpStatusCode)429, "{\"type\":\"error\",\"error\":{\"type\":\"rate_limit_error\",\"code\":\"rate_limited\",\"message\":\"devagar\"},\"request_id\":\"req_3\"}");
        if (ServerErrorOnCalls.Contains(MessageCalls))
            return Json(HttpStatusCode.InternalServerError, """{"type":"error","error":{"type":"api_error","code":"upstream_unavailable","message":"falha"},"request_id":"req_2"}""");

        Spent += SpentPerMessage;
        var text = IsJudgeBody(body) ? VerdictFor(body) : AnswerFor(body);
        var payload = JsonSerializer.Serialize(new
        {
            id = "msg_" + MessageCalls,
            type = "message",
            role = "assistant",
            model = "orbita-economico",
            content = new[] { new { type = "text", text } },
            stop_reason = IsJudgeBody(body) && JudgeStopReason is not null ? JudgeStopReason : "end_turn",
            stop_sequence = (string?)null,
            usage = new { input_tokens = 10, output_tokens = 5 },
        });
        return Json(HttpStatusCode.OK, payload);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static EvalCase Case(string id = "c1", string alias = "orbita-economico", string prompt = "pergunta do caso") =>
        new(id, "Office", alias, null, prompt, ["critério objetivo"], 200);

    /// <summary>Cliente sem espera real: as esperas pedidas (rate limit) ficam em <paramref name="waits"/>.</summary>
    public static GatewayClient Client(FakeGateway fake, List<TimeSpan>? waits = null) =>
        new(new HttpClient(fake), "http://gateway.test", (t, _) => { waits?.Add(t); return Task.CompletedTask; });
}
