namespace Lispish.LanguageServer;

/// <summary>What to add to a warning: a line that says what to do, and the fixes that do it.</summary>
internal sealed record Advice(string? Hint, Func<string, TextRange, IEnumerable<DocumentFix>> Fixes)
{
    /// <summary>The names that may have been meant by one that is written inside what a warning underlines.</summary>
    public static Advice? Near(string written, IReadOnlyList<string> meant)
    {
        var names = meant.Where(n => !n.Contains('%')).ToList();
        return names.Count == 0 ? null : new Advice(Suggest.DidYouMean(names), Renames(written, names));
    }

    public static Func<string, TextRange, IEnumerable<DocumentFix>> Renames(string written, IReadOnlyList<string> names) =>
        (text, range) =>
        {
            var at = text.AsSpan(range.Start, range.End - range.Start).LastIndexOf(written);
            if (at < 0) return [];
            var (start, sure) = (range.Start + at, names.Count == 1 ? Confidence.Likely : Confidence.Suggestion);
            return names.Select(n => new DocumentFix($"Did you mean {n}?", sure, [(start, start + written.Length, n)]));
        };
}
