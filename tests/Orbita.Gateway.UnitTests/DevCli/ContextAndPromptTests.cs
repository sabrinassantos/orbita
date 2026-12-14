using Orbita.Dev.Cli;

namespace Orbita.Gateway.UnitTests.DevCli;

public class ContextAndPromptTests
{
    [Fact]
    public void Two_files_are_read_in_order_and_summarised()
    {
        using var h = new CliHarness();
        var a = h.TempFile("A.cs", "class A { }");
        var b = h.TempFile("B.cs", "class B { }  // ação");

        var files = ContextFiles.Read([a, b]);

        Assert.Equal([a, b], files.Select(f => f.Path));
        Assert.Equal("2 arquivos de contexto, 31 caracteres.", ReviewPrompt.Summary(files));
        Assert.Equal("Sem arquivos de contexto.", ReviewPrompt.Summary([]));
    }

    [Fact]
    public void A_file_with_a_null_byte_is_refused_naming_it()
    {
        using var h = new CliHarness();
        var path = h.TempFile("img.png", [0x89, 0x50, 0x00, 0x47]);

        var ex = Assert.Throws<InputException>(() => ContextFiles.Read([path]));

        Assert.Contains(path, ex.Message);
        Assert.Contains("binário", ex.Message);
    }

    [Fact]
    public void Invalid_utf8_a_directory_and_a_missing_path_are_refused()
    {
        using var h = new CliHarness();
        var latin1 = h.TempFile("x.txt", [0x63, 0xE3, 0x6F]); // "cão" em Latin-1, inválido em UTF-8

        Assert.Contains("UTF-8", Assert.Throws<InputException>(() => ContextFiles.Read([latin1])).Message);
        Assert.Contains("pastas", Assert.Throws<InputException>(() => ContextFiles.Read([Path.GetDirectoryName(latin1)!])).Message);
        Assert.Contains("não encontrado", Assert.Throws<InputException>(() => ContextFiles.Read(["nao-existe.cs"])).Message);
    }

    [Fact]
    public void The_prompt_has_the_diff_then_each_file_with_its_path()
    {
        var prompt = ReviewPrompt.Build("diff --git a/A.cs\n+x\n", [new("src/A.cs", "class A { }"), new("src/B.cs", "class B { }")]);

        var diff = prompt.IndexOf("=== DIFF ===", StringComparison.Ordinal);
        var a = prompt.IndexOf("=== ARQUIVO: src/A.cs ===", StringComparison.Ordinal);
        var b = prompt.IndexOf("=== ARQUIVO: src/B.cs ===", StringComparison.Ordinal);
        Assert.True(diff == 0 && diff < a && a < b);
        Assert.Contains("class B { }", prompt);
    }
}
