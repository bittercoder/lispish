using Lispish.LanguageServer;

namespace Lispish.Playground;

/// <summary>Something wrong with a program, found without running it.</summary>
/// <param name="Start">Where what is wrong starts in the source.</param>
/// <param name="Length">How long it is, which is 0 where something is missing.</param>
/// <param name="Severity">"error" or "warning".</param>
/// <param name="Message">What is wrong and, on a further line, what to do about it.</param>
/// <param name="Fixes">The ways to put it right.</param>
public sealed record PlaygroundProblem(
    int Start, int Length, string Severity, string Message, IReadOnlyList<PlaygroundFix> Fixes);

/// <summary>What is said of the name at a place in a program.</summary>
/// <param name="Start">Where the name starts.</param>
/// <param name="Length">How long it is.</param>
/// <param name="Markdown">What an editor shows of it.</param>
public sealed record PlaygroundHover(int Start, int Length, string Markdown);

/// <summary>
/// Looks at a program without running it, for the Playground's editor: what is wrong with it, and what a name in it is.
/// It is what <c>lispish check</c> and VS Code say.
/// </summary>
public sealed class PlaygroundChecker
{
    private readonly Lazy<Checker> _checker = new(() =>
    {
        var evaluator = new Evaluator();
        Unavailable.In(evaluator);
        return new Checker(() => evaluator);
    });

    /// <summary>What is wrong with the program, in the order of where it is.</summary>
    public IReadOnlyList<PlaygroundProblem> Check(string source)
    {
        var findings = _checker.Value.CheckText(source).ToList();
        var closed = Closed(source);
        // What does not parse is judged as far as it has been written.
        if (closed != source) findings.AddRange(_checker.Value.CheckText(closed).Where(f => f.Range.Start < source.Length));

        return [.. findings
            .Where(f => f.Severity <= 2) // errors and warnings
            .OrderBy(f => f.Range.Start)
            .Select(f =>
            {
                var (start, length) = Marked(source, f.Range);
                return new PlaygroundProblem(
                    start, length, f.Severity == 1 ? "error" : "warning",
                    Said(f),
                    [.. f.Fixes.Where(fix => fix.Edits.All(e => e.End <= source.Length))
                        .Select(fix => new PlaygroundFix(fix.Title, Applied(source, fix.Edits)))]);
            })];
    }

    /// <summary>What the name at an offset is, or null if there is nothing to say of what is there.</summary>
    public PlaygroundHover? Hover(string source, int offset) =>
        offset >= 0 && offset < source.Length && _checker.Value.Hover(Closed(source), offset) is var (range, markdown)
            ? new PlaygroundHover(range.Start, range.End - range.Start, markdown)
            : null;

    // What is underlined. What is missing at the end of a line or of the program has no character of its own, so the one
    // before it is marked.
    private static (int Start, int Length) Marked(string source, TextRange range)
    {
        var start = Math.Min(range.Start, source.Length);
        var length = Math.Min(range.End, source.Length) - start;
        if (source.AsSpan(start, length).ContainsAnyExcept('\r', '\n')) return (start, length);
        var before = source.AsSpan(0, start).TrimEnd().Length;
        return before > 0 ? (before - 1, 1) : (start, length);
    }

    // All that was said of it, without the code, which the editor shows.
    private static string Said(Finding finding)
    {
        string?[] parts = finding.Whole is { } whole
            ? [finding.Message, whole.Text, With(whole.ExpectedIntro, whole.Expected), With(whole.ActualIntro, whole.Actual), finding.Hint]
            : [finding.Message, finding.Hint];
        return string.Join("\n\n", parts.Where(p => !string.IsNullOrEmpty(p)).Distinct());
    }

    private static string? With(string? intro, string? value) =>
        value is null ? null : $"{intro}\n    {value.Replace("\n", "\n    ")}";

    // On a line of its own, as a comment would take a bracket that was put after it.
    private static string Closed(string source) =>
        Brackets.Closers(source + "\n", source.Length + 1) is { Length: > 0 } closers ? source + "\n" + closers : source;

    private static string Applied(string source, IReadOnlyList<(int Start, int End, string Text)> edits) =>
        edits.OrderByDescending(e => e.Start)
            .Aggregate(source, (text, e) => text[..e.Start] + e.Text + text[e.End..]);
}
