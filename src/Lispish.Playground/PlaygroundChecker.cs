using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Lispish.LanguageServer;

namespace Lispish.Playground;

/// <summary>Something wrong with a program, found without running it.</summary>
/// <param name="Start">Where what is wrong starts in the source.</param>
/// <param name="Length">How long it is, which is 0 where something is missing.</param>
/// <param name="Severity">"error" or "warning".</param>
/// <param name="Message">What is wrong and, on a further line, what to do about it.</param>
/// <param name="Fixes">The ways to put it right.</param>
public sealed record PlaygroundProblem(
    int Start, int Length, string Severity, string Message, IReadOnlyList<PlaygroundFix> Fixes)
{
    /// <summary>The kind of problem, such as "Wrong type".</summary>
    public required string Title { get; init; }

    /// <summary>What is wrong, in one line.</summary>
    public required string Headline { get; init; }

    /// <summary>More on why, or null.</summary>
    public string? Text { get; init; }

    /// <summary>What was wanted, such as a type or how a call is written, or null.</summary>
    public string? Expected { get; init; }

    /// <summary>The sentence that introduces <see cref="Expected"/>, or null.</summary>
    public string? ExpectedIntro { get; init; }

    /// <summary>What was found in its place, or null.</summary>
    public string? Actual { get; init; }

    /// <summary>The sentence that introduces <see cref="Actual"/>, or null.</summary>
    public string? ActualIntro { get; init; }

    /// <summary>What to do about it, or null.</summary>
    public string? Hint { get; init; }

    /// <summary>Other places in the program that help to explain it, such as a parameter's declaration.</summary>
    public IReadOnlyList<PlaygroundPlace> Related { get; init; } = [];
}

/// <summary>A place in a program that helps to explain a problem.</summary>
/// <param name="Start">Where it starts in the source.</param>
/// <param name="Length">How long it is.</param>
/// <param name="Message">What is there.</param>
public sealed record PlaygroundPlace(int Start, int Length, string Message);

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
    // What hovering has found at each offset of a text, null where there was nothing to say.
    private readonly ConditionalWeakTable<string, Dictionary<int, PlaygroundHover?>> _hovered = [];

    private readonly Lazy<Checker> _checker = new(() =>
    {
        var evaluator = new Evaluator();
        Unavailable.In(evaluator);
        return new Checker(() => evaluator);
    });

    /// <summary>What is wrong with the program, in the order of where it is.</summary>
    public IReadOnlyList<PlaygroundProblem> Check(string source)
    {
        source = SameText.Of(source);
        return [.. _checker.Value.CheckText(source)
            .Where(f => f.Severity <= 2) // errors and warnings
            .OrderBy(f => f.Range.Start)
            .Select(f =>
            {
                var (start, length) = Marked(source, f.Range);
                return Problem(
                    f, start, length, [.. f.Fixes.Select(fix => new PlaygroundFix(fix.Title, Applied(source, fix.Edits)))]);
            })];
    }

    /// <summary>What the name at an offset is, or null if there is nothing to say of what is there.</summary>
    public PlaygroundHover? Hover(string source, int offset)
    {
        if (offset < 0 || offset >= source.Length) return null;
        var text = SameText.Of(source);
        var said = _hovered.GetOrCreateValue(text);
        if (said.TryGetValue(offset, out var before)) return before;
        var hover = _checker.Value.Hover(text, offset) is var (range, markdown)
            ? new PlaygroundHover(range.Start, range.End - range.Start, markdown)
            : null;
        said[offset] = hover;

        // A pointer moves about within a name, so what is said of a plain one is kept for all of it. A name with parts,
        // such as Alias:member, has more than one thing to be said of it.
        if (hover is not null && text.AsSpan(hover.Start, hover.Length).IndexOfAny(':', '.', '/') < 0)
            for (var at = hover.Start; at < hover.Start + hover.Length; at++)
                said[at] = hover;
        return hover;
    }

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

    private static PlaygroundProblem Problem(Finding finding, int start, int length, IReadOnlyList<PlaygroundFix> fixes)
    {
        var whole = finding.Whole;
        // A label such as "this is an Integer" does not say what is wrong, as the card has no source beside it.
        var labelled = whole is { Expected: not null, Actual: not null }
            || finding.Message.StartsWith("this ", StringComparison.Ordinal);
        var said = finding.Headline ?? (labelled && finding.Detail is { } detail ? detail : finding.Message);
        var lines = said.Split('\n', 2);
        string?[] more = [lines.Length > 1 ? lines[1].Trim() : null, whole?.Text];
        var text = string.Join("\n\n", more.Where(p => !string.IsNullOrEmpty(p)).Distinct());
        return new PlaygroundProblem(
            start, length, finding.Severity == 1 ? "error" : "warning", Said(finding), fixes)
        {
            Title = whole?.Title ?? TitleOf(finding.Code),
            Headline = lines[0],
            Text = text.Length > 0 ? text : null,
            Expected = whole?.Expected,
            ExpectedIntro = whole?.Expected is null ? null : whole.ExpectedIntro,
            Actual = whole?.Actual,
            ActualIntro = whole?.Actual is null ? null : whole.ActualIntro,
            Hint = finding.CardHint ?? (string.IsNullOrEmpty(finding.Hint) ? null : AsCode(finding.Hint, lines[0])),
            Related = [.. finding.Related.Select(r => new PlaygroundPlace(r.Range.Start, r.Range.End - r.Range.Start, r.Message))]
        };
    }

    // The names that the headline shows as code are shown so in the advice too, as is a type written with brackets. A name that is also an article, and
    // code that the advice quotes on an indented line, are left as they are.
    private static string AsCode(string hint, string headline)
    {
        var names = headline.Split('`').Where((name, i) => i % 2 == 1 && name is not ("a" or "an")).Distinct().ToList();
        return string.Join('\n', hint.Split('\n').Select(line => line.StartsWith("    ", StringComparison.Ordinal)
            ? line
            : names.Aggregate(TypesAsCode(line), (said, name) => Regex.Replace(said,
                $@"(?<=\b(?:Give|Declare|declare|Make|let|start|for|type of) ){Regex.Escape(name)}(?![\w?!*/-])",
                _ => $"`{name}`"))));
    }

    // Such as (or Seq nil), outside what is already code.
    private static string TypesAsCode(string line) => string.Join('`', line.Split('`').Select((part, i) => i % 2 == 1
        ? part
        : Regex.Replace(part, @"\((?:or|List|Vector|Set|Map|Seq) (?:[^()]|\((?:[^()])*\))*\)", "`$0`")));

    private static string TitleOf(string? code) => code switch
    {
        null => "Problem",
        "undefined-symbol" => "Not defined",
        _ => char.ToUpperInvariant(code[0]) + code[1..].Replace('-', ' ')
    };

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

    private static string Applied(string source, IReadOnlyList<(int Start, int End, string Text)> edits) =>
        edits.OrderByDescending(e => e.Start)
            .Aggregate(source, (text, e) => text[..e.Start] + e.Text + text[e.End..]);
}
