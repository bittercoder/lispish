using Lispish;

namespace Lispish.Tests;

/// <summary>A reader for text that is not s-expressions can be added without changes to what uses readers.</summary>
public class ToyReaderTests : IClassFixture<ToyReaderTests.Registered>, IDisposable
{
    private readonly ScriptFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    public sealed class Registered : IDisposable
    {
        private readonly IDisposable _registration = Readers.Register("toy.lines", new LineReader());

        public void Dispose() => _registration.Dispose();
    }

    // Each line is a call, written as its function and then its arguments, which are integers, names and "strings"
    // without spaces.
    internal sealed class LineReader : ILispReader
    {
        public ReaderCapabilities Capabilities => ReaderCapabilities.None;

        public bool IsBlank(char c) => char.IsWhiteSpace(c);

        public SExprBase? Read(string text, ref TextPoint at, int file, int entry)
        {
            var (start, line, column) = at;
            while (start < text.Length && char.IsWhiteSpace(text[start]))
                (start, line, column) = text[start] == '\n' ? (start + 1, line + 1, 1) : (start + 1, line, column + 1);
            var end = EndOfLine(text, start);
            at = new TextPoint(end, line, column + end - start);
            if (start == end) return null;

            var items = new System.Collections.Generic.List<SExprBase>();
            foreach (var word in text[start..end].Split(' '))
            {
                var position = SourcePosition.At(line, column, file, entry);
                items.Add(long.TryParse(word, out var number) ? new IntValue(number) { Position = position }
                    : word.StartsWith('"') ? new StringValue(word.Trim('"')) { Position = position }
                    : new Symbol(word) { Position = position });
                column += word.Length + 1;
            }

            var rest = Lispish.List.Empty;
            for (var i = items.Count - 1; i > 0; i--) rest = Lispish.List.Cons(items[i], rest);
            return Lispish.List.Cons(items[0], rest, items[0].Position);
        }

        public SExprBase ReadOne(string text) => Readers.Lispish.ReadOne(text);

        public int? EndOfExpression(string text, int start) => EndOfLine(text, start);

        private static int EndOfLine(string text, int start) =>
            text.IndexOf('\n', start) is var end and >= 0 ? end : text.Length;
    }

    [Fact]
    public void AProgramInItRunsFromAFile()
    {
        _folder.Write("toy/lines.lsp", "(module toy.lines)");
        var main = _folder.Write("main.lsp", "(require toy.lines)\ndef width 6\n* width 7\n");
        using var evaluator = new Evaluator();

        Assert.Equal("42", evaluator.EvalFile(main).ToSyntax());
    }

    [Fact]
    public void AnErrorInItIsShownWhereItWasWritten()
    {
        _folder.Write("toy/lines.lsp", "(module toy.lines)");
        var main = _folder.Write("main.lsp", "(require toy.lines)\n+ 1 nothing\n");
        using var evaluator = new Evaluator();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalFile(main));

        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("main.lsp:2:5", shown);
        Assert.Contains("^^^^^^^ nothing is named nothing", shown);
    }

    [Fact]
    public void NoFixWritesSExpressionsIntoItsText()
    {
        _folder.Write("toy/lines.lsp", "(module toy.lines)");
        var main = _folder.Write("main.lsp", "(require toy.lines)\nprintn 1\n");
        using var evaluator = new Evaluator();

        var error = Assert.Throws<EvalException>(() => evaluator.EvalFile(main));

        Assert.Contains("println", DiagnosticRenderer.Render(error));
        Assert.Empty(error.Diagnostic.Fixes);
    }

    [Fact]
    public void ToolsThatItDoesNotSupportLeaveItsTextAlone()
    {
        const string text = "(require toy.lines)\nprintln (a\n";

        Assert.Equal(text, Formatter.Format(text));
        Assert.Null(Brackets.Closers(text, text.Length));
        Assert.All(Highlighter.Classify(text), style => Assert.Equal(Style.Plain, style));
    }
}
