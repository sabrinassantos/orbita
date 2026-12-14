namespace Orbita.Dev.Cli;

/// <summary>Usuário de teste do emissor de desenvolvimento. Os `sub` são os do seed (db/seed/R__seed_dev.sql); só existe em Development.</summary>
public sealed record DevUser(string Name, string Sub, string Tenant)
{
    public static readonly IReadOnlyList<DevUser> All =
    [
        new("ana", "a0000000-0000-4000-8000-000000000001", "vertice"),
        new("bruno", "b0000000-0000-4000-8000-000000000002", "acme"),
    ];

    public static DevUser Find(string name) =>
        All.FirstOrDefault(u => u.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new InputException($"Usuário de teste desconhecido: '{name}'. Valores aceitos: {string.Join(", ", All.Select(u => u.Name))}.");
}

public sealed record CliOptions(
    string Command,
    string? Diff,
    IReadOnlyList<string> Contexts,
    string? Agent,
    string Repo,
    DevUser User,
    bool Json)
{
    public const string Usage = """
        Uso:
          orbita review --diff <ref> [--context <arquivo>]... [--agent <arquivo>] [--repo <pasta>] [--user ana|bruno]
          orbita usage [--json] [--user ana|bruno]

        Variáveis: ORBITA_GATEWAY_URL (padrão http://127.0.0.1:8080), ORBITA_TOKEN (usa o token informado, sem chamar /dev/token),
        ORBITA_TIMEOUT_SECONDS (padrão 120).
        Saída: 0 ok; 1 uso ou entrada inválida; 2 o Gateway recusou; 3 configuração ou conexão.
        """;

    public static CliOptions Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0) throw new InputException("Informe um comando: review ou usage.");
        var command = args[0];
        if (command is not ("review" or "usage")) throw new InputException($"Comando desconhecido: '{command}'. Use review ou usage.");

        string? diff = null, agent = null, user = null, repo = null;
        var json = false;
        var contexts = new List<string>();

        for (var i = 1; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--diff": diff = Value(args, ref i); break;
                case "--context": contexts.Add(Value(args, ref i)); break;
                case "--agent": agent = Value(args, ref i); break;
                case "--repo": repo = Value(args, ref i); break;
                case "--user": user = Value(args, ref i); break;
                case "--json": json = true; break;
                default: throw new InputException($"Opção desconhecida: '{args[i]}'.");
            }
        }

        if (command == "review")
        {
            if (json) throw new InputException("A opção --json só vale para o comando usage.");
            if (string.IsNullOrWhiteSpace(diff)) throw new InputException("O comando review exige --diff <ref> (por exemplo, --diff HEAD~1).");
            // Uma referência que começa com '-' viraria opção do git.
            if (diff.StartsWith('-')) throw new InputException($"Referência inválida para --diff: '{diff}'.");
        }
        else if (diff is not null || contexts.Count > 0 || agent is not null || repo is not null)
        {
            throw new InputException("As opções --diff, --context, --agent e --repo só valem para o comando review.");
        }

        return new CliOptions(command, diff, contexts, agent, repo ?? ".", DevUser.Find(user ?? "ana"), json);
    }

    private static string Value(IReadOnlyList<string> args, ref int i)
    {
        var name = args[i];
        if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            throw new InputException($"A opção {name} exige um valor.");
        return args[++i];
    }
}
