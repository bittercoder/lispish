using System.Text.RegularExpressions;
using Lispish;

namespace Lispish.Tests;

/// <summary><see cref="Formatter"/> re-indents code and tidies its spacing, keeping comments and line breaks.</summary>
public class FormatterTests
{
    private static string Lines(params string[] lines) => string.Join("\n", lines) + "\n";

    private const string Require = "(require lispish.common-lisp)\n";

    private static void Formats(string source, string expected)
    {
        var formatted = Formatter.Format(source);
        Assert.Equal(expected, formatted);
        Assert.Equal(expected, Formatter.Format(formatted));
    }

    [Fact]
    public void IndentsBodiesByTwoAndAlignsArguments() => Formats(
        Lines("(defn sum-to [n]", "(if (= n 0)", "0", "          (+ n (sum-to (- n 1)))))"),
        Lines("(defn sum-to [n]", "  (if (= n 0)", "      0", "      (+ n (sum-to (- n 1)))))"));

    // As lispish new writes it, and the projects page shows it.
    [Fact]
    public void KeepsAProjectFileAsItIsWritten()
    {
        var written = Lines("(project todo", "  (:lispish \"0.2\")", "  (:packages (\"Newtonsoft.Json\" \"13.0.3\"))",
            "  (:main \"src/app.lsp\"))");
        Formats(written, written);
        Formats(Lines("(project todo", "(:lispish \"0.2\")", "         (:main \"a.lsp\"))"),
            Lines("(project todo", "  (:lispish \"0.2\")", "  (:main \"a.lsp\"))"));
    }

    [Fact]
    public void AFunctionNamedProjectLinesUpItsArguments() =>
        Formats(Lines("(project frame :a", ":b)"), Lines("(project frame :a", "         :b)"));

    [Theory]
    [InlineData("(f  #(1   2)  #C(1 2)  #c(3 4))", "(f #(1 2) #C(1 2) #c(3 4))\n")]
    [InlineData("(f #x1F #b101 0b11 3d0 #\\u03BB)", "(f #x1F #b101 0b11 3d0 #\\u03BB)\n")]
    [InlineData("#(  1\n2 )", "#(1\n  2)\n")]
    public void TheCommonLispReaderSyntaxIsKept(string source, string expected) =>
        Formats(Require + source, Require + expected);

    [Theory]
    [InlineData("  (  +   1\t2  )  ", "(+ 1 2)\n")]
    [InlineData("(list 0xFF 1.50 \\( \"a  ;b\" ##NaN)", "(list 0xFF 1.50 \\( \"a  ;b\" ##NaN)\n")]
    [InlineData("' (a ~@ b `c)", "'(a ~@b `c)\n")]
    [InlineData("(f Dictionary<string,int>)", "(f Dictionary<string,int>)\n")]
    [InlineData("", "")]
    public void TidiesSpacingAndKeepsSpelling(string source, string expected) => Formats(source, expected);

    [Fact]
    public void KeepsOneBlankLine() => Formats("\n\n(a)\n\n\n\n(b)\n\n", Lines("(a)", "", "(b)"));

    [Fact]
    public void KeepsComments() => Formats(
        Lines("; top", "(defn f [x]   ; trailing", "      ; own line", "#| block", "   kept |#", "  x ; last", "  )"),
        Lines("; top", "(defn f [x]   ; trailing", "  ; own line", "  #| block", "   kept |#", "  x ; last", "  )"));

    [Fact]
    public void PullsUpClosingBrackets() => Formats("(do\n  (a)\n  )\n", Lines("(do", "  (a))"));

    [Fact]
    public void IndentsListsOfDataByOne() => Formats(
        Lines("(let [a 1", "b 2]", "'(x", "y))"),
        Lines("(let [a 1", "      b 2]", "  '(x", "    y))"));

    [Fact]
    public void KnowsClassMembers() => Formats(
        Lines("(defclass C", "(:implements I", "(Compare (this a b)", "0))", "(method M (this (x int)) int", "x))"),
        Lines("(defclass C", "  (:implements I", "    (Compare (this a b)", "      0))", "  (method M (this (x int)) int", "    x))"));

    [Fact]
    public void LearnsFromMacrosWithABody() => Formats(
        Lines("(defmacro unless-nil [x & body]", "x)", "(unless-nil y", "(f))"),
        Lines("(defmacro unless-nil [x & body]", "  x)", "(unless-nil y", "  (f))"));

    [Fact]
    public void KeepsWindowsLineEndings() => Formats("(do\r\n(a))\r\n", "(do\r\n  (a))\r\n");

    [Fact]
    public void RejectsCodeThatDoesNotParse() => Assert.Throws<ParseException>(() => Formatter.Format("(a"));

    [Theory]
    [InlineData("src/Lispish.Web/web.lsp")]
    [InlineData("examples/todo-api/todo.lsp")]
    [InlineData("examples/unions/unions.lsp")]
    [InlineData("examples/coffee-shop/shop.lsp")]
    public void LeavesTheRepositorysCodeAsItIs(string path)
    {
        var source = File.ReadAllText(Path.Combine(Root, path));
        Assert.Equal(source, Formatter.Format(source));
    }

    [Fact]
    public void LeavesTheCoreLibraryAsItIs()
    {
        var files = Directory.GetFiles(Path.Combine(Root, "src/Lispish/lib/core"), "*.lsp");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            Assert.True(source == Formatter.Format(source), file + " is not formatted");
        }
    }

    private static void Fits(int width, string source, string expected)
    {
        var formatted = Formatter.Format(source, width);
        Assert.Equal(expected, formatted);
        Assert.Equal(expected, Formatter.Format(formatted, width));
        Assert.Equal(Parser.ParseAll(source), Parser.ParseAll(formatted));
    }

    [Fact]
    public void BreaksABodyOntoItsOwnLines() => Fits(30,
        "(defn sum-to [n] (if (= n 0) 0 (+ n (sum-to (- n 1)))))",
        Lines("(defn sum-to [n]", "  (if (= n 0)", "      0", "      (+ n (sum-to (- n 1)))))"));

    [Fact]
    public void LeavesALineThatFits() => Fits(20, "(defn f [x] x)", "(defn f [x] x)\n");

    [Fact]
    public void NeverJoinsLines() => Fits(80, "(f a\n b)", Lines("(f a", "   b)"));

    [Fact]
    public void KeepsPairsTogether() => Fits(24,
        "(let [first-one 1 second-one 2] (cond (= a b) first-one :else second-one))",
        Lines("(let [first-one 1", "      second-one 2]", "  (cond (= a b) first-one", "        :else second-one))"));

    [Fact]
    public void KeepsAKeywordWithItsValue() => Fits(24,
        "(serve :urls \"http://a\" :name \"b\")",
        Lines("(serve :urls \"http://a\"", "       :name \"b\")"));

    [Fact]
    public void KeepsTheRestMarkerWithItsName() => Fits(14,
        "(fn [first & more] 1)",
        Lines("(fn [first", "     & more]", "  1)"));

    [Fact]
    public void StartsOnTheNextLineWhenArgumentsCannotLineUp() => Fits(24,
        "(a-very-long-name (another-one x) y)",
        Lines("(a-very-long-name", " (another-one x)", " y)"));

    [Fact]
    public void BreaksALineThatWasAlreadyPartOfABrokenList() => Fits(20,
        "(list a\n (alpha beta) (gamma delta) e)",
        Lines("(list a", "      (alpha beta)", "      (gamma delta)", "      e)"));

    [Fact]
    public void LeavesWhatCannotBeBroken() => Fits(10, "(f \"a long string that stays\")",
        Lines("(f", " \"a long string that stays\")"));

    [Fact]
    public void RejectsAWidthThatIsNotPositive() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Formatter.Format("a", 0));

    private static string Root
    {
        get
        {
            var folder = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(folder, "Lispish.slnx"))) folder = Path.GetDirectoryName(folder)!;
            return folder;
        }
    }

    // Every .lsp file, and every example in the documentation.
    private static IEnumerable<string> Samples()
    {
        foreach (var folder in new[] { "src", "examples" })
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root, folder), "*.lsp", SearchOption.AllDirectories))
            yield return File.ReadAllText(file);

        foreach (var page in Directory.EnumerateFiles(Path.Combine(Root, "site"), "*.md"))
        foreach (Match fence in Regex.Matches(File.ReadAllText(page), "^```lisp[^\n]*\n(.*?)^```",
                     RegexOptions.Multiline | RegexOptions.Singleline))
            yield return fence.Groups[1].Value;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(100)]
    [InlineData(60)]
    [InlineData(30)]
    [InlineData(1)]
    public void ChangesNothingButTheLayout(int? width)
    {
        var count = 0;
        foreach (var sample in Samples())
        {
            // As written, and with everything that can be on one line.
            var squashed = Regex.IsMatch(sample, "[;\"|]") ? sample : sample.ReplaceLineEndings(" ");
            foreach (var source in new[] { sample, squashed })
            {
                var formatted = Formatter.Format(source, width);
                Assert.Equal(Parser.ParseAll(source), Parser.ParseAll(formatted));
                Assert.Equal(formatted, Formatter.Format(formatted, width));
                count++;
            }
        }

        Assert.True(count > 100);
    }

    [Theory]
    [InlineData("a ; note\n,")]
    [InlineData("[a ; note\n,]")]
    [InlineData("(f a ; note\n ,)")]
    public void ACommaIsNotMovedIntoALineComment(string source)
    {
        var formatted = Formatter.Format(source);

        Assert.DoesNotContain("note,", formatted);
        Assert.Contains(",", formatted);
        Assert.Equal(formatted, Formatter.Format(formatted));
    }
}
