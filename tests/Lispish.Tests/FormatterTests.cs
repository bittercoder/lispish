using Lispish;

namespace Lispish.Tests;

/// <summary><see cref="Formatter"/> re-indents code and tidies its spacing, keeping comments and line breaks.</summary>
public class FormatterTests
{
    private static string Lines(params string[] lines) => string.Join("\n", lines) + "\n";

    private static void Formats(string source, string expected)
    {
        var formatted = Formatter.Format(source);
        Assert.Equal(expected, formatted);
        Assert.Equal(expected, Formatter.Format(formatted));
    }

    [Fact]
    public void IndentsBodiesByTwoAndAlignsArguments() => Formats(
        Lines("(define (sum-to n)", "(if (= n 0)", "0", "          (+ n (sum-to (- n 1)))))"),
        Lines("(define (sum-to n)", "  (if (= n 0)", "      0", "      (+ n (sum-to (- n 1)))))"));

    [Theory]
    [InlineData("  (  +   1\t2  )  ", "(+ 1 2)\n")]
    [InlineData("(list 0xFF 1.50 #\\( \"a  ;b\" ##NaN)", "(list 0xFF 1.50 #\\( \"a  ;b\" ##NaN)\n")]
    [InlineData("' (a ,@ b `c)", "'(a ,@b `c)\n")]
    [InlineData("(f Dictionary<string,int>)", "(f Dictionary<string,int>)\n")]
    [InlineData("", "")]
    public void TidiesSpacingAndKeepsSpelling(string source, string expected) => Formats(source, expected);

    [Fact]
    public void KeepsOneBlankLine() => Formats("\n\n(a)\n\n\n\n(b)\n\n", Lines("(a)", "", "(b)"));

    [Fact]
    public void KeepsComments() => Formats(
        Lines("; top", "(define (f x)   ; trailing", "      ; own line", "#| block", "   kept |#", "  x ; last", "  )"),
        Lines("; top", "(define (f x)   ; trailing", "  ; own line", "  #| block", "   kept |#", "  x ; last", "  )"));

    [Fact]
    public void PullsUpClosingBrackets() => Formats("(do\n  (a)\n  )\n", Lines("(do", "  (a))"));

    [Fact]
    public void IndentsListsOfDataByOne() => Formats(
        Lines("(let (a 1", "b 2)", "'(x", "y))"),
        Lines("(let (a 1", "      b 2)", "  '(x", "    y))"));

    [Fact]
    public void KnowsClassMembers() => Formats(
        Lines("(defclass C", "(:implements I", "(Compare (this a b)", "0))", "(method M (this (x int)) int", "x))"),
        Lines("(defclass C", "  (:implements I", "    (Compare (this a b)", "      0))", "  (method M (this (x int)) int", "    x))"));

    [Fact]
    public void LearnsFromMacrosWithABody() => Formats(
        Lines("(defmacro unless-nil (x & body)", "x)", "(unless-nil y", "(f))"),
        Lines("(defmacro unless-nil (x & body)", "  x)", "(unless-nil y", "  (f))"));

    [Fact]
    public void KeepsWindowsLineEndings() => Formats("(do\r\n(a))\r\n", "(do\r\n  (a))\r\n");

    [Fact]
    public void RejectsCodeThatDoesNotParse() => Assert.Throws<ParseException>(() => Formatter.Format("(a"));

    [Theory]
    [InlineData("src/Lispish/core.lsp")]
    [InlineData("src/Lispish.Web/web.lsp")]
    [InlineData("examples/todo-api/todo.lsp")]
    public void LeavesTheRepositorysCodeAsItIs(string path)
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Lispish.slnx"))) folder = Path.GetDirectoryName(folder)!;
        var source = File.ReadAllText(Path.Combine(folder, path));
        Assert.Equal(source, Formatter.Format(source));
    }
}
