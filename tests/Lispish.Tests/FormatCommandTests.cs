using System.Text;
using Lispish;

namespace Lispish.Tests;

/// <summary>Formatting as Lispish, the command line and the REPL offer it.</summary>
public sealed class FormatCommandTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("lispish-fmt").FullName;
    private readonly StringWriter _output = new() { NewLine = "\n" };
    private readonly StringWriter _errors = new() { NewLine = "\n" };

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private int Run(string input, params string[] args) =>
        FormatCommand.Run(args, new StringReader(input), _output, _errors);

    [Fact]
    public void Says_what_it_waits_for_at_a_terminal()
    {
        Assert.Equal(0, FormatCommand.Run([], new StringReader("( a )"), _output, _errors, terminal: true));

        Assert.Equal("(a)\n", _output.ToString());
        Assert.Equal("lispish fmt: reading code to format from standard input. End it with Ctrl+D "
                     + "(Ctrl+Z then Enter on Windows). To format the files of a folder, name it: lispish fmt .\n",
            _errors.ToString());
    }

    [Fact]
    public void Says_nothing_of_input_that_is_piped()
    {
        Run("( a )");

        Assert.Equal("", _errors.ToString());
    }

    private static string Eval(string source)
    {
        using var own = new Evaluator();
        return own.Eval(Parser.Parse(source)).ToSyntax();
    }

    [Theory]
    [InlineData("(format-code \"(do\\n(a))\")", "\"(do\\n  (a))\\n\"")]
    [InlineData("(format-code \"(when a b)\" :width 6)", "\"(when a\\n  b)\\n\"")]
    public void LispishCanFormatCode(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(format-code 1)", "format-code: expected a string, got 1")]
    [InlineData("(format-code \"a\" :width 0)", "format-code expects (format-code text) or (format-code text :width columns)")]
    [InlineData("(format-code \"(a\")", "format-code: Unterminated list, missing ')' (line 1, column 1)")]
    public void ReportsMistakes(string source, string message) =>
        Assert.Equal(message, Assert.Throws<EvalException>(() => Eval(source)).Detail);

    [Fact]
    public void A_folder_that_cannot_be_read_is_said()
    {
        // Skipped by returning early, which the analyzer of platforms understands.
        if (OperatingSystem.IsWindows()) return;
        Write("shut/a.lsp", "( a )");
        var shut = Path.Combine(_folder, "shut");
        File.SetUnixFileMode(shut, UnixFileMode.None);
        try
        {
            Assert.Equal(2, Run("", _folder));
            Assert.StartsWith(shut + ": ", _errors.ToString());
        }
        finally
        {
            File.SetUnixFileMode(shut, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void RewritesFilesAndFolders()
    {
        var one = Write("one.lsp", "( a )");
        var two = Write("sub/two.lsp", "(do\n(b))\n");
        var other = Write("sub/other.txt", "( c )");

        Assert.Equal(0, Run("", one, Path.Combine(_folder, "sub")));

        Assert.Equal("(a)\n", File.ReadAllText(one));
        Assert.Equal("(do\n  (b))\n", File.ReadAllText(two));
        Assert.Equal("( c )", File.ReadAllText(other));
        Assert.Equal($"{one}\n{two}\n", _output.ToString());
    }

    [Fact]
    public void ChecksWithoutWriting()
    {
        var untidy = Write("untidy.lsp", "( a )");
        var tidy = Write("tidy.lsp", "(a)\n");

        Assert.Equal(1, Run("", "--check", untidy, tidy));
        Assert.Equal("( a )", File.ReadAllText(untidy));
        Assert.Equal($"{untidy}\n", _output.ToString());
        Assert.Equal(0, Run("", "--check", tidy));
    }

    [Fact]
    public void FormatsStandardInput()
    {
        Assert.Equal(0, Run("(when a b)", "--width", "6"));
        Assert.Equal("(when a\n  b)\n", _output.ToString());
    }

    [Fact]
    public void KeepsAByteOrderMark()
    {
        var path = Path.Combine(_folder, "bom.lsp");
        File.WriteAllText(path, "( a )", new UTF8Encoding(true));
        Run("", path);
        Assert.Equal([0xEF, 0xBB, 0xBF, (byte)'(', (byte)'a', (byte)')', (byte)'\n'], File.ReadAllBytes(path));
    }

    [Fact]
    public void LeavesBadFilesAndCarriesOn()
    {
        var broken = Write("broken.lsp", "(a");
        var binary = Path.Combine(_folder, "binary.lsp");
        File.WriteAllBytes(binary, [(byte)'"', 0xFF, (byte)'"']);
        var fine = Write("fine.lsp", "( a )");

        Assert.Equal(2, Run("", broken, binary, Path.Combine(_folder, "missing.lsp"), fine));

        Assert.Equal("(a", File.ReadAllText(broken));
        Assert.Equal([(byte)'"', 0xFF, (byte)'"'], File.ReadAllBytes(binary));
        Assert.Equal("(a)\n", File.ReadAllText(fine));
        // What does not parse is shown in place; the other two are a line each.
        Assert.Contains($"┌─ {broken}:1:1", _errors.ToString());
        Assert.Contains("1 │ (a", _errors.ToString());
        Assert.Contains("binary.lsp: ", _errors.ToString());
        Assert.Contains("missing.lsp: ", _errors.ToString());
    }

    [Theory]
    [InlineData("--width")]
    [InlineData("--width", "0")]
    [InlineData("--width", "wide")]
    [InlineData("--unknown")]
    public void RejectsBadOptions(params string[] args)
    {
        Assert.Equal(2, Run("", args));
        Assert.Contains("Usage: lispish fmt", _errors.ToString());
    }

    private string Repl(params string[] lines)
    {
        var output = new StringWriter { NewLine = "\n" };
        global::Lispish.Repl.Run(new StringReader(string.Join("\n", lines)), output);
        return output.ToString();
    }

    [Fact]
    public void TheReplFormatsTheLastInput() =>
        Assert.Contains("(define (f x)\n  x)\n", Repl("(define (f x)", "x)", "(fmt)"));

    [Fact]
    public void TheReplFormatsToAWidth() => Assert.Contains("(list 1\n      2)\n", Repl("(list 1 2)", "(fmt 7)"));

    [Fact]
    public void TheReplShowsAFileFormattedWithoutChangingIt()
    {
        var path = Write("shown.lsp", "( shown )");
        Assert.Contains("(shown)\n", Repl($"(fmt \"{path}\")"));
        Assert.Equal("( shown )", File.ReadAllText(path));
    }

    [Fact]
    public void TheReplSaysWhenThereIsNothingToFormat()
    {
        Assert.Contains("error: Nothing to format yet", Repl("(fmt)"));
        Assert.Contains("error: ", Repl("(fmt \"no-such-file.lsp\")"));
    }
}
