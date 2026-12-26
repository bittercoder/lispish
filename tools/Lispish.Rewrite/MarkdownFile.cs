using System.Text.RegularExpressions;

namespace Lispish.Rewrite;

internal static partial class MarkdownFile
{
    private sealed record Line(int Start, int End, int Next);

    private sealed record Block(string Info, int Indent, List<Line> Lines);

    public static FileRewrite Rewrite(string text, Options? options = null, bool commonLisp = false)
    {
        options ??= Options.All;
        var (blocks, prose) = Split(text);
        var edits = new List<Edit>();
        var notes = new List<Note>();
        var usesCommonLisp = blocks.Any(b => TextOf(text, b).Contains("lispish.common-lisp", StringComparison.Ordinal));
        foreach (var block in blocks)
        {
            var before = edits.Count;
            var isCommonLisp = commonLisp || Detection.LooksCommonLisp(TextOf(text, block));
            Rewrite(text, block, options, isCommonLisp, edits, notes);
            var guessed = isCommonLisp && !commonLisp
                          && !TextOf(text, block).Contains("(require lispish.common-lisp", StringComparison.Ordinal);
            if (guessed && edits.Count == before && Detection.HasOldSyntax(TextOf(text, block)))
                notes.Add(new Note(StartOf(block), NoteKind.CommonLispCheck,
                    "left as Common Lisp, though it does not require it: check this block"));
            if (usesCommonLisp && !isCommonLisp && edits.Count > before
                && !TextOf(text, block).Contains("lispish.common-lisp", StringComparison.Ordinal))
                notes.Add(new Note(StartOf(block), NoteKind.CommonLispCheck, "rewritten, on a page that uses Common Lisp mode: check this block"));
        }

        ReportSpans(prose, notes);
        return FileRewrite.From(text, edits, notes);
    }

    private static int StartOf(Block block) => block.Lines.Count > 0 ? block.Lines[0].Start : 0;

    private static string TextOf(string text, Block block) =>
        block.Lines.Count > 0 ? text[StartOf(block)..block.Lines[^1].End] : "";

    // The blocks, and the text with them blanked out.
    private static (List<Block>, string) Split(string text)
    {
        var blocks = new List<Block>();
        var prose = text.ToCharArray();
        Block? block = null;
        var fence = "";
        for (var start = 0; start < text.Length;)
        {
            var newline = text.IndexOf('\n', start);
            var next = newline < 0 ? text.Length : newline + 1;
            var end = newline < 0 ? text.Length : newline;
            if (end > start && text[end - 1] == '\r') end--;
            var line = text[start..end];

            var marker = Fence().Match(line);
            if (block is null && marker.Success)
            {
                fence = marker.Groups["fence"].Value;
                block = new Block(marker.Groups["info"].Value, marker.Groups["indent"].Length, []);
                blocks.Add(block);
            }
            else if (block is not null && line.Trim().StartsWith(fence, StringComparison.Ordinal)
                     && line.Trim().Trim(fence[0]).Length == 0)
                block = null;
            else if (block is not null)
            {
                block.Lines.Add(new Line(start, end, next));
            }
            else
            {
                start = next;
                continue;
            }

            for (var i = start; i < end; i++) prose[i] = ' ';
            start = next;
        }

        return (blocks, new string(prose));
    }

    private static void Rewrite(
        string text, Block block, Options options, bool commonLisp, List<Edit> edits, List<Note> notes)
    {
        switch (block.Info)
        {
            case "lisp":
                Code(text, block, block.Lines, 0, options, commonLisp, edits, notes);
                break;
            case "compare":
                var lispish = false;
                var side = new List<Line>();
                foreach (var line in block.Lines.Append(null))
                {
                    var written = line is null ? "===" : text[line.Start..line.End].Trim();
                    if (written is "---" or "===")
                    {
                        if (lispish) Code(text, block, side, 0, options, commonLisp, edits, notes);
                        side = [];
                        lispish = written == "---";
                    }
                    else side.Add(line!);
                }

                break;
            case "repl":
                Session(text, block, options, commonLisp, edits, notes);
                break;
            case "csharp":
                if (block.Lines.Count == 0) break;
                var rewritten = CSharpFile.Rewrite(TextOf(text, block), options, commonLisp);
                var offset = StartOf(block);
                edits.AddRange(rewritten.Edits.Select(e => Shift(e, offset)));
                notes.AddRange(rewritten.Notes.Select(n => n with { Offset = n.Offset + offset }));
                break;
            default:
                foreach (var line in block.Lines.Where(l => Detection.HasOldSyntax(text.AsSpan(l.Start, l.End - l.Start))))
                    notes.Add(new Note(line.Start, NoteKind.OtherBlock,
                        $"a {(block.Info.Length > 0 ? block.Info : "plain")} block has the old syntax; left"));
                break;
        }
    }

    private static Edit Shift(Edit edit, int by) => edit with
    {
        Start = edit.Start + by,
        End = edit.End + by,
        Pieces = [.. edit.Pieces.Select(p => p is Move move ? new Move(move.Start + by, move.End + by) : p)]
    };

    // Each input of a REPL session, which goes on to further lines while it is not all there.
    private static void Session(
        string text, Block block, Options options, bool commonLisp, List<Edit> edits, List<Note> notes)
    {
        const string prompt = "lispish> ";
        for (var i = 0; i < block.Lines.Count; i++)
        {
            var line = block.Lines[i];
            var written = text[line.Start..line.End];
            var at = written.IndexOf(prompt, StringComparison.Ordinal);
            if (at < 0)
            {
                if (Detection.HasOldSyntax(written)) notes.Add(new Note(line.Start, NoteKind.ReplOutput, "repl output has the old syntax; left"));
                continue;
            }

            var input = new List<Line> { line };
            var skip = at + prompt.Length;
            while (!IsComplete(Join(text, block, input, skip).Code) && i + 1 < block.Lines.Count)
                input.Add(block.Lines[++i]);
            Code(text, block, input, skip, options, commonLisp, edits, notes);
        }
    }

    private static bool IsComplete(string code)
    {
        try
        {
            Reader.Read(code);
            return true;
        }
        catch (ReadException e)
        {
            return !e.Unfinished;
        }
    }

    private static Embedded Join(string text, Block block, List<Line> lines, int skip)
    {
        var indent = new string(' ', block.Indent);
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var code = new Embedded(lines.Count > 0 ? lines[0].Start : 0,
            s => s.ReplaceLineEndings("\n").Replace("\n", newline + indent));
        for (var i = 0; i < lines.Count; i++)
        {
            var from = lines[i].Start;
            var strip = i == 0 && skip > 0 ? skip : block.Indent;
            for (var k = 0; k < strip && from < lines[i].End && (i == 0 && skip > 0 || text[from] == ' '); k++) from++;
            for (var at = from; at < lines[i].End; at++) code.Add(text[at], at, at + 1);
            if (i < lines.Count - 1) code.Add('\n', lines[i].End, lines[i].Next);
        }

        return code;
    }

    private static void Code(string text, Block block, List<Line> lines, int skip, Options options, bool commonLisp,
        List<Edit> edits, List<Note> notes) =>
        Join(text, block, lines, skip).Rewrite(options, commonLisp, edits, notes);

    private static void ReportSpans(string prose, List<Note> notes)
    {
        foreach (Match span in CodeSpan().Matches(prose))
        {
            var code = span.Groups["code"].Value;
            if (Detection.HasOldSyntax(code) || Forms.OldNames.Contains(code))
                notes.Add(new Note(span.Index, NoteKind.InlineCode, $"inline code has the old syntax: `{code.ReplaceLineEndings(" ")}`"));
        }
    }

    [GeneratedRegex(@"^(?<indent>\s*)(?<fence>`{3,}|~{3,})\s*(?<info>[^\s`]*)")]
    private static partial Regex Fence();

    [GeneratedRegex(@"(?<!`)(?<ticks>`+)(?!`)(?<code>(?:(?!\k<ticks>)(?!\n[ \t]*\r?\n).)+)\k<ticks>(?!`)", RegexOptions.Singleline)]
    private static partial Regex CodeSpan();
}
