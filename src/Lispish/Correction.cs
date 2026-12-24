namespace Lispish;

/// <summary>One of an error's fixes, made in the source that it is a fix of.</summary>
/// <param name="Title">What the fix does.</param>
/// <param name="Code">The source with the change made in it.</param>
/// <param name="Runnable">False if there is a part of the code still to fill in.</param>
/// <param name="File">The file that the source is, or null for what was typed or given.</param>
public sealed record Correction(string Title, string Code, bool Runnable, string? File)
{
    /// <summary>The fixes of an error that can be made in source that is still to be had.</summary>
    public static IReadOnlyList<Correction> Of(Exception error)
    {
        var diagnostic = error switch
        {
            EvalException raised => raised.Diagnostic,
            ParseException unread => unread.Diagnostic,
            _ => null
        };
        if (diagnostic is null) return [];

        var found = new System.Collections.Generic.List<Correction>();
        foreach (var fix in diagnostic.Fixes)
        {
            if (fix.Edits.Count == 0) continue;
            var sources = fix.Edits.Select(e => SourceStore.Find(e.At) ?? diagnostic.Source).Distinct().ToList();
            if (sources is not [{ } source] || fix.Edits.Any(e => Fix.OffsetOf(source.Text, e.At) is null)) continue;
            found.Add(new Correction(fix.Title, Fix.Apply(source.Text, fix.Edits),
                !fix.Edits.Any(e => Fix.HasPlaceholder(e.Text)), source.Name));
        }

        return found;
    }
}
