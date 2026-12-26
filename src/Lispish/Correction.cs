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
                !fix.Edits.Any(e => Fix.HasPlaceholder(e.Text)), source.Name)
            {
                Written = source,
                Places = [..fix.Edits.Select(e => e.At)]
            });
        }

        return found;
    }

    // The source before the change, and where in it the changes are.
    private SourceText Written { get; init; } = new(null, "");
    private IReadOnlyList<SourcePosition> Places { get; init; } = [];

    /// <summary>
    /// What to run to put the fix in place where what ran before the error is still there, as in a REPL, so that
    /// nothing is done twice. That is the form that failed and those after it, with any definition before them that the
    /// fix changes. A fix of code entered earlier gives the definitions it changes.
    /// </summary>
    /// <param name="failedAt">
    /// Where the top-level form that failed starts, an unknown position if it is not known, or null if the source did
    /// not parse, so that none of it has run.
    /// </param>
    /// <returns>
    /// The code, and whether to run it. It is not to be run where the fix changes something that has run and is more
    /// than a definition; the code is then what was changed, to show.
    /// </returns>
    internal (string Code, bool Runs) Again(SourcePosition? failedAt)
    {
        if (failedAt is not { } failed) return (Code, true);
        var reader = SourceReading.StartOf(Written);
        if (Forms(Written.Text, reader) is not { } before || Forms(Code, reader) is not { } after || before.Count != after.Count)
            return (Code, false);

        var changed = Places.Select(place => FormAt(before, place)).Where(i => i >= 0).Distinct().Order().ToList();
        var current = failed.Entry > 0 && Places.All(place => place.Entry == failed.Entry);
        var from = current ? Math.Max(FormAt(before, failed), 0) : after.Count;
        if (current && from == 0) return (Code, true);

        var earlier = changed.Where(i => i < from).ToList();
        if (!earlier.All(i => IsDefinition(after[i])))
            return (string.Join("\n", changed.Select(i => Text(after[i]))), false);

        var again = earlier.Select(i => Text(after[i]));
        if (from < after.Count) again = again.Append(Code[Fix.OffsetOf(Code, after[from].Position)!.Value..]);
        return (string.Join("\n", again), true);
    }

    private static IReadOnlyList<SExprBase>? Forms(string text, ILispReader reader)
    {
        try
        {
            return SourceReading.ReadAll(text, start: reader).Forms;
        }
        catch (ParseException)
        {
            return null;
        }
    }

    // The last form that starts at or before a place.
    private static int FormAt(IReadOnlyList<SExprBase> forms, SourcePosition place)
    {
        var found = -1;
        while (found + 1 < forms.Count && forms[found + 1].Position is var start
               && (start.Line, start.Column).CompareTo((place.Line, place.Column)) <= 0)
            found++;
        return found;
    }

    private string Text(SExprBase form)
    {
        var start = Fix.OffsetOf(Code, form.Position)!.Value;
        return Code[start..(Parser.EndOfExpression(Written with { Text = Code }, start) ?? Code.Length)];
    }

    // Whether running a form again does nothing but define what it defines.
    private static bool IsDefinition(SExprBase form) =>
        form is List { IsEmpty: false, First: Symbol { Package: null } head } list && head.Name switch
        {
            "defun" or "defmacro" or "define-macro" => true,
            var name when DefinitionHeads.IsDefn(name) => true,
            var name when DefinitionHeads.IsDefine(name) => list.Count > 2 && (list[1] is List
                || list[list.Count - 1] is List { IsEmpty: false, First: Symbol function }
                && (function.Name == "=>" || DefinitionHeads.IsLambda(function.Name))),
            _ => false
        };
}
