using System.Text.RegularExpressions;
using Lispish.Playground;

namespace Lispish.Site.Tests;

/// <summary>
/// Runs a page's example as the browser does, on its own, and compares what it shows with what its comments expect.
/// <list type="bullet">
/// <item><c>;=> text</c>: the value of the expression before it is shown as exactly this.</item>
/// <item><c>;out> text</c>: a line that was printed. Where there are any, they are all that was printed since the
/// last expectations.</item>
/// <item><c>;mermaid> text</c> and <c>;as media/type> text</c>: the last rich value shown has this as its text of that
/// media type (<c>text/vnd.mermaid</c> for the first).</item>
/// <item><c>;error> text</c>: the expression fails, with an error containing this. Nothing may follow it.</item>
/// </list>
/// Each may end a line of code or be on a line of its own below it. An error that is not expected is a failure.
/// </summary>
internal static partial class ExampleChecker
{
    // What looks to be meant as an expectation, so that a misspelt one is not passed over.
    [GeneratedRegex(@"^;+\s*(=>|out>|error>|mermaid>|as\s+[\w.+-]+/[\w.+-]+)")]
    private static partial Regex Intended();

    [GeneratedRegex(@"^;as\s+([\w.+-]+/[\w.+-]+)>(.*)$", RegexOptions.Singleline)]
    private static partial Regex AsMediaType();

    private const string Mermaid = "text/vnd.mermaid";

    private sealed record Expectation(int Line, string Kind, string Text, string? MediaType = null);

    /// <summary>Returns what is wrong, a message each, which starts with the line of the page.</summary>
    public static async Task<IReadOnlyList<string>> Check(Example example, TimeSpan limit)
    {
        var run = Task.Run(() => Run(example));
        return await Task.WhenAny(run, Task.Delay(limit)) == run
            ? await run
            : [$"line {example.Line}: the example did not finish within {limit.TotalSeconds} seconds"];
    }

    private static async Task<IReadOnlyList<string>> Run(Example example)
    {
        var lines = example.Source.ReplaceLineEndings("\n").Split('\n');
        var problems = new List<string>();
        var expected = Expectations(example, string.Join('\n', lines), problems);
        if (problems.Count > 0) return problems;
        if (PlaygroundSession.IsIncomplete(example.Source))
            return [$"line {example.Line}: Parse error: the example stops inside a list, string or comment"];

        var shown = new List<PlaygroundOutput>();
        // A process prints on its own thread while the run shows values on another, so the list is locked.
        var session = new PlaygroundSession(output =>
        {
            lock (shown) shown.Add(output);
        });

        // The example is run in parts, each ending with a run of expectations, so that what they are of is known.
        var start = 0;
        for (var end = 0; end < lines.Length; end++)
        {
            var last = end + 1 == lines.Length;
            var continued = !last && expected[end + 1] is not null && lines[end + 1].TrimStart().StartsWith(';');
            if (!last && (expected[end] is null || continued)) continue;

            var first = start;
            var expectations = expected[first..(end + 1)].OfType<Expectation>().ToList();
            start = end + 1;

            // Blank lines in place of what has been run keep the line numbers of errors those of the example.
            var part = new string('\n', first) + string.Join('\n', lines[first..start]);
            if (PlaygroundSession.IsIncomplete(part))
                return [$"line {example.Line + end}: an expectation is inside an expression; put it after the end"];

            lock (shown) shown.Clear();
            await session.RunAsync(part);
            List<PlaygroundOutput> output;
            lock (shown) output = shown.ToList();

            Compare(example.Line + first, output, expectations, problems);

            if (output.Any(o => o.Kind == OutputKind.Error))
            {
                var rest = string.Join('\n', lines[start..]);
                if (HasCode(rest))
                    problems.Add($"line {example.Line + start}: what follows an error is never run");
                break;
            }
        }

        return problems;
    }

    private static bool HasCode(string source)
    {
        var comments = Highlighting.Spans(source).Where(span => span.Class == "comment").ToList();
        return source.Where((c, i) => !char.IsWhiteSpace(c) && !comments.Any(s => i >= s.Start && i < s.Start + s.Length))
            .Any();
    }

    // What each line expects, if anything.
    private static Expectation?[] Expectations(Example example, string source, List<string> problems)
    {
        var expected = new Expectation?[source.Count(c => c == '\n') + 1];
        foreach (var span in Highlighting.Spans(source).Where(span => span.Class == "comment"))
        {
            var comment = source.Substring(span.Start, span.Length).TrimEnd();
            if (!Intended().IsMatch(comment)) continue;

            var line = source.AsSpan(0, span.Start).Count('\n');
            var kind = new[] { ";=>", ";out>", ";error>", ";mermaid>" }.FirstOrDefault(comment.StartsWith);
            var media = kind is null && AsMediaType().Match(comment) is { Success: true } m ? m : null;
            if (media is not null) kind = ";as";
            var text = media is not null ? media.Groups[2].Value : kind is null ? "" : comment[kind.Length..];
            text = kind == ";out>" && text.StartsWith(' ') ? text[1..] : text.Trim();

            if (kind is null || (kind != ";out>" && text.Length == 0) || (kind == ";out>" && comment == kind))
                problems.Add($"line {example.Line + line}: '{comment}' is not ;=> value, ;out> text, ;error> text, " +
                             ";mermaid> source or ;as media/type> text");
            else
                expected[line] = new Expectation(example.Line + line, kind, text,
                    media?.Groups[1].Value ?? (kind == ";mermaid>" ? Mermaid : null));
        }

        return expected;
    }

    private static void Compare(
        int line, List<PlaygroundOutput> output, List<Expectation> expectations, List<string> problems)
    {
        // What is shown, and the message, which is what code that catches the error sees.
        var errors = output.Where(o => o.Kind == OutputKind.Error).Select(o => $"{o.Text}\n{o.Message}").ToList();
        var expectedErrors = expectations.Where(e => e.Kind == ";error>").ToList();

        foreach (var error in errors.Where(error => !expectedErrors.Any(e => error.Contains(e.Text))))
            problems.Add($"line {line}: {error}");
        foreach (var e in expectedErrors.Where(e => !errors.Any(error => error.Contains(e.Text))))
            problems.Add($"line {e.Line}: expected ;error> {e.Text}");
        if (errors.Count > 0 && expectedErrors.Count == 0) return;

        foreach (var e in expectations.Where(e => e.Kind == ";=>"))
        {
            // The note that there is more of a long sequence follows its first page. A rich value is compared by its plain text.
            var value = output.LastOrDefault(o => o.Kind is OutputKind.Value or OutputKind.Rich && !o.Text.StartsWith("; "))?.Text;
            if (value != e.Text)
                problems.Add($"line {e.Line}: expected ;=> {e.Text}, got {value ?? "no value"}");
        }

        var bundle = output.LastOrDefault(o => o.Kind == OutputKind.Rich)?.Bundle;
        foreach (var e in expectations.Where(e => e.MediaType is not null))
        {
            var got = bundle is not null && bundle.TryGetValue(e.MediaType!, out var shown) ? shown : null;
            if (got != e.Text)
                problems.Add($"line {e.Line}: expected {(e.Kind == ";as" ? $";as {e.MediaType}>" : e.Kind)} {e.Text}, " +
                             $"got {got ?? $"no {e.MediaType}"}");
        }

        var lines = expectations.Where(e => e.Kind == ";out>").ToList();
        if (lines.Count == 0) return;

        var printed = string.Concat(output.Where(o => o.Kind == OutputKind.Printed).Select(o => o.Text))
            .ReplaceLineEndings("\n");
        if (printed.EndsWith('\n')) printed = printed[..^1];
        var wanted = string.Join('\n', lines.Select(e => e.Text));
        if (printed != wanted)
            problems.Add($"line {lines[0].Line}: printed \"{printed}\", expected \"{wanted}\"");
    }
}
