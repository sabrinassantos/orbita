namespace Orbita.Dev.Cli;

/// <summary>
/// Os comandos `review` e `usage`. Tudo o que toca o mundo entra por parâmetro (saídas, ambiente, HTTP e git), para testar sem processo.
/// A revisão vai para a saída padrão; resumo, medidor e avisos vão para a saída de erro (`orbita review ... &gt; revisao.md`).
/// </summary>
public sealed class CliApp(HttpMessageHandler handler, TimeSpan timeout, IGit git, TextWriter stdout, TextWriter stderr, Func<string, string?> env)
{
#pragma warning disable S1075 // Padrão de desenvolvimento: o Gateway local do compose; ORBITA_GATEWAY_URL o substitui.
    public const string DefaultGatewayUrl = "http://127.0.0.1:8080";
#pragma warning restore S1075

    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken ct = default)
    {
        try
        {
            if (IsHelp(args)) { await stdout.WriteLineAsync(CliOptions.Usage); return 0; }
            var options = CliOptions.Parse(args);
            return options.Command == "review" ? await ReviewAsync(options, ct) : await UsageAsync(options, ct);
        }
        catch (InputException e)
        {
            await stderr.WriteLineAsync(e.Message);
            await stderr.WriteLineAsync();
            await stderr.WriteLineAsync(CliOptions.Usage);
            return 1;
        }
        catch (GatewayRefusedException e)
        {
            await stderr.WriteLineAsync(GatewayErrors.Describe(e));
            return 2;
        }
        catch (ConnectionException e)
        {
            await stderr.WriteLineAsync(e.Message);
            return 3;
        }
    }

    private static bool IsHelp(IReadOnlyList<string> args) => args.Count > 0 && args[0] is "-h" or "--help" or "help";

    private string GatewayUrl => env("ORBITA_GATEWAY_URL") is { } url && !string.IsNullOrWhiteSpace(url) ? url : DefaultGatewayUrl;

    private Task<GatewaySession> OpenAsync(CliOptions o, CancellationToken ct)
    {
        if (!Uri.TryCreate(GatewayUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ConnectionException($"ORBITA_GATEWAY_URL inválida: '{GatewayUrl}' (use algo como http://127.0.0.1:8080).");
        var capture = new CaptureHandler(handler);
        // O handler é de quem chamou (Program ou teste): não é descartado aqui.
        var http = new HttpClient(capture, disposeHandler: false) { Timeout = timeout };
        return GatewaySession.OpenAsync(http, capture, GatewayUrl, env("ORBITA_TOKEN"), o.User, ct);
    }

    private async Task<int> ReviewAsync(CliOptions o, CancellationToken ct)
    {
        // Toda a validação local vem antes de qualquer chamada ao Gateway.
        var agent = AgentDefinition.Load(o.Agent ?? AgentDefinition.DefaultPath());
        var context = ContextFiles.Read(o.Contexts);
        var diff = await ReadDiffAsync(o, ct);

        await stderr.WriteLineAsync($"Agente '{agent.Name}' ({agent.Model}). {ReviewPrompt.Summary(context)}");
        var session = await OpenAsync(o, ct);
        var review = await session.SendAsync(agent, ReviewPrompt.Build(diff, context), ct);

        if (string.IsNullOrWhiteSpace(review))
        {
            await stderr.WriteLineAsync("O modelo não devolveu texto. Tente de novo.");
            return 2;
        }

        await stdout.WriteLineAsync(review.TrimEnd());
        await PrintMeterAsync(session, ct);
        return 0;
    }

    private async Task<string> ReadDiffAsync(CliOptions o, CancellationToken ct)
    {
        if (!Directory.Exists(o.Repo)) throw new InputException($"A pasta de --repo não existe: {o.Repo}");
        var result = await git.DiffAsync(o.Repo, o.Diff!, ct);
        if (result.ExitCode != 0)
        {
            // Só o que o git diz sobre o repositório e a referência; o diff em si nunca entra aqui.
            throw new InputException(result.Error.Contains("not a git repository", StringComparison.OrdinalIgnoreCase)
                ? $"A pasta '{o.Repo}' não é um repositório Git."
                : $"O Git não encontrou a referência '{o.Diff}' (ou o diff falhou).");
        }
        if (string.IsNullOrWhiteSpace(result.Output)) throw new InputException($"Não há alterações para revisar em '{o.Diff}'.");
        return result.Output;
    }

    private async Task PrintMeterAsync(GatewaySession session, CancellationToken ct)
    {
        try
        {
            await stderr.WriteLineAsync();
            await stderr.WriteLineAsync(UsageMeter.Format(await session.GetUsageJsonAsync(ct)));
        }
        catch (Exception e) when (e is GatewayRefusedException or ConnectionException)
        {
            // A revisão já foi entregue: o medidor falhar não a desfaz.
            await stderr.WriteLineAsync("Não consegui ler o consumo agora (o medidor falhou); a revisão acima está completa.");
        }
    }

    private async Task<int> UsageAsync(CliOptions o, CancellationToken ct)
    {
        var json = await (await OpenAsync(o, ct)).GetUsageJsonAsync(ct);
        await stdout.WriteLineAsync(o.Json ? json : UsageMeter.Format(json));
        return 0;
    }
}
