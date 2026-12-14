namespace Orbita.Architecture.Tests;

/// <summary>Raiz do repositório e leitura do <c>infra/docker-compose.yml</c> sem Docker, compartilhadas pelos testes de regra.</summary>
internal static class ComposeFile
{
    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Orbita.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Orbita.sln não encontrado acima de " + AppContext.BaseDirectory);
    }

    /// <summary>Linhas do bloco de um serviço (de <c>  nome:</c> até o próximo item de dois espaços de indentação).</summary>
    public static List<string> Service(string name)
    {
        var lines = File.ReadAllLines(Path.Combine(RepoRoot(), "infra", "docker-compose.yml"));
        var start = Array.FindIndex(lines, l => l == $"  {name}:");
        Assert.True(start >= 0, $"Serviço {name} não existe no compose.");
        return lines.Skip(start + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("   ")).ToList();
    }
}
