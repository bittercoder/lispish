using Lispish.Rewrite;

namespace Lispish.Rewrite.Tests;

public sealed class CommandTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rewrite").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string File(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    private static (int Exit, string Output) Run(params string[] arguments)
    {
        var output = new StringWriter();
        var exit = Command.Run(arguments, output);
        return (exit, output.ToString());
    }

    [Fact]
    public void RewritesEachKindOfFileUnderAFolder()
    {
        var lsp = File("a.lsp", "(define x 1)\n(define y '(define z 1))\n");
        var page = File("docs/b.md", "```lisp\n(define x 1)\n```\n");
        var code = File("c.cs", "var x = \"(define x 1)\";\n");
        var built = File("bin/d.lsp", "(define x 1)");
        var elsewhere = File("worktrees/e.lsp", "(define x 1)");

        var (exit, output) = Run("rewrite", _folder);

        Assert.Equal(0, exit);
        Assert.Equal("(def x 1)\n(def y '(define z 1))\n", System.IO.File.ReadAllText(lsp));
        Assert.Equal("```lisp\n(def x 1)\n```\n", System.IO.File.ReadAllText(page));
        Assert.Equal("var x = \"(def x 1)\";\n", System.IO.File.ReadAllText(code));
        Assert.Equal("(define x 1)", System.IO.File.ReadAllText(built));
        Assert.Equal("(define x 1)", System.IO.File.ReadAllText(elsewhere));
        Assert.Contains("a.lsp: defs 2", output);
        Assert.Contains("a.lsp:2: old form in quoted data", output);
    }

    [Theory]
    [InlineData("--only", "vectors", "(define x [1])")]
    [InlineData("--except", "vectors,chars", "(def x #(1))")]
    public void SwitchesCategories(string option, string value, string after)
    {
        var lsp = File("a.lsp", "(define x #(1))");
        Run("rewrite", option, value, lsp);
        Assert.Equal(after, System.IO.File.ReadAllText(lsp));
    }

    [Fact]
    public void CountsTheUnsurePlacesByKind()
    {
        File("a.lsp", "(f a, b) (map lambda xs) (map define xs)");
        var (_, output) = Run("rewrite", _folder);
        Assert.Contains("2 an old name used other than to call it", output);
        Assert.Contains("1 a comma outside a backquote", output);
    }

    [Fact]
    public void ChangesNothingOnADryRun()
    {
        var lsp = File("a.lsp", "(define x 1)");
        var (_, output) = Run("rewrite", "--dry-run", lsp);
        Assert.Equal("(define x 1)", System.IO.File.ReadAllText(lsp));
        Assert.Contains("defs 1", output);
    }

    [Fact]
    public void TakesTheKindOfFileFromAnOption()
    {
        var other = File("a.txt", "(define x 1)");
        Run("rewrite", "--as", "lsp", other);
        Assert.Equal("(def x 1)", System.IO.File.ReadAllText(other));
    }

    [Fact]
    public void GoesOnPastAFileItCannotRead()
    {
        File("a.lsp", "(define x");
        var good = File("b.lsp", "(define x 1)");
        var (_, output) = Run("rewrite", _folder);
        Assert.Equal("(def x 1)", System.IO.File.ReadAllText(good));
        Assert.Contains("a.lsp:1: not read", output);
    }

    [Theory]
    [InlineData]
    [InlineData("rewrite")]
    [InlineData("rewrite", "--only", "nothing", "x")]
    [InlineData("rewrite", "no-such-file.lsp")]
    public void SaysWhenItIsUsedWrongly(params string[] arguments) => Assert.Equal(2, Run(arguments).Exit);
}
