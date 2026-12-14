using System.Text.RegularExpressions;
using Orbita.Evals;

namespace Orbita.Gateway.IntegrationTests.Api;

/// <summary>Leitura de arquivos dos evals: os casos versionados em <c>evals/cases</c>, o diretório ausente e a gravação do relatório sem sobrescrever.</summary>
public partial class EvalFilesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "orbita-evalfiles-" + Guid.NewGuid().ToString("N"));

    public EvalFilesTests() => Directory.CreateDirectory(_dir);
    public void Dispose()
    {
        GC.SuppressFinalize(this);
        Directory.Delete(_dir, true);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Orbita.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Orbita.sln não encontrado");
    }

    [Fact]
    public void A_missing_directory_is_a_config_error() =>
        Assert.Throws<EvalConfigException>(() => CaseLoader.Load(Path.Combine(_dir, "nao-existe")));

    [Fact]
    public void An_empty_directory_is_a_config_error() =>
        Assert.Throws<EvalConfigException>(() => CaseLoader.Load(_dir));

    [Fact]
    public void A_valid_file_on_disk_loads()
    {
        File.WriteAllText(Path.Combine(_dir, "a.json"), """{"id":"c1","alias":"orbita-economico","prompt":"oi","rubric":["x"],"max_tokens":100}""");
        Assert.Equal("c1", Assert.Single(CaseLoader.Load(_dir)).Id);
    }

    [Fact]
    public void An_existing_report_is_never_overwritten()
    {
        var first = ReportWriter.Write(_dir, new DateOnly(2026, 12, 14), "primeiro");
        var second = ReportWriter.Write(_dir, new DateOnly(2026, 12, 14), "segundo");
        var third = ReportWriter.Write(_dir, new DateOnly(2026, 12, 14), "terceiro");

        Assert.Equal("evals-2026-12-14.md", Path.GetFileName(first));
        Assert.Equal("evals-2026-12-14-2.md", Path.GetFileName(second));
        Assert.Equal("evals-2026-12-14-3.md", Path.GetFileName(third));
        Assert.Equal("primeiro", File.ReadAllText(first));
    }

    // ---- os casos reais do repositório ----

    private static IReadOnlyList<EvalCase> RealCases() => CaseLoader.Load(Path.Combine(RepoRoot(), "evals", "cases"));

    [Fact]
    public void The_repository_has_six_valid_cases_covering_the_six_themes()
    {
        var ids = RealCases().Select(c => c.Id).ToHashSet();
        Assert.Equal(
            new HashSet<string>
            {
                "office-resumo-sem-invencao", "pii-reidentificacao", "dev-review-problema-real",
                "economico-basta", "nao-inventa", "formato-pedido",
            },
            ids);
    }

    [GeneratedRegex(@"\b\d{3}\.\d{3}\.\d{3}-\d{2}\b")]
    private static partial Regex Cpf();

    [GeneratedRegex(@"\w[\w.+-]*@[\w-]+(\.[\w-]+)+")]
    private static partial Regex Email();

    private static bool ValidCpf(string cpf)
    {
        var d = cpf.Where(char.IsDigit).Select(c => c - '0').ToArray();
        if (d.Length != 11 || d.Distinct().Count() == 1) return false;
        foreach (var n in new[] { 9, 10 })
        {
            var sum = Enumerable.Range(0, n).Sum(i => d[i] * (n + 1 - i));
            if ((sum * 10) % 11 % 10 != d[n]) return false;
        }
        return true;
    }

    [Fact]
    public void Every_cpf_in_the_cases_has_valid_check_digits_and_every_email_is_example_com()
    {
        var all = RealCases().SelectMany(c => c.Rubric.Append(c.Prompt).Append(c.System ?? "")).ToList();

        var cpfs = all.SelectMany(t => Cpf().Matches(t).Select(m => m.Value)).ToList();
        Assert.NotEmpty(cpfs);
        Assert.All(cpfs, cpf => Assert.True(ValidCpf(cpf), $"CPF sem dígitos verificadores válidos: {cpf}"));

        var emails = all.SelectMany(t => Email().Matches(t).Select(m => m.Value)).ToList();
        Assert.NotEmpty(emails);
        Assert.All(emails, e => Assert.EndsWith("@example.com", e));
    }

    [Fact]
    public void The_pii_case_checks_the_original_values_in_code_not_through_the_judge()
    {
        var c = RealCases().Single(x => x.Id == "pii-reidentificacao");

        Assert.Equal(["529.982.247-25", "ana.souza@example.com"], c.MustContain);
        Assert.NotEmpty(c.MustNotMatch!);
        // O juiz também passa pelo mascaramento: a rubrica não pode depender de ele ver o valor literal.
        Assert.DoesNotContain(c.Rubric, r => r.Contains("529.982.247-25") || r.Contains("ana.souza@example.com"));
    }
}
