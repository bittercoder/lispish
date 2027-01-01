namespace Lispish;

/// <summary>Finishing code that stops inside a list, map or set.</summary>
public static class Brackets
{
    /// <summary>
    /// The closing brackets to type at the cursor, to finish the forms that are open there, in the order they are typed: none
    /// where the text after it closes them already, and null where something other than a bracket is missing, as inside a
    /// string. Where the text is unfinished elsewhere too, all that the forms at the cursor need.
    /// </summary>
    public static string? Closers(string source, int cursor)
    {
        if (!SourceReading.CapabilitiesOf(source).HasFlag(ReaderCapabilities.BracketCompletion)) return null;
        cursor = Math.Clamp(cursor, 0, source.Length);
        var (before, after) = (source[..cursor], source[cursor..]);
        if (Missing(before) is not { } needed) return null;
        // As many as leave the text needing fewest more: the text after the cursor may close some already, or be unfinished itself.
        var (best, fewest) = (needed, int.MaxValue);
        for (var count = 0; count <= needed.Length; count++)
            if (Missing(before + needed[..count] + after) is { } left && left.Length < fewest)
                (best, fewest) = (needed[..count], left.Length);
        return best;
    }

    // The text with what closes it put after it, or the text itself where it needs nothing. The closers go on a line of
    // their own, as a comment would take a bracket that was put after it.
    internal static string Closed(string source) =>
        SourceReading.CapabilitiesOf(source).HasFlag(ReaderCapabilities.BracketCompletion)
        && Missing(source + "\n") is { Length: > 0 } closers
            ? source + "\n" + closers
            : source;

    // The brackets that text that stops inside a list, map or set is missing.
    private static string? Missing(string source)
    {
        var closers = new System.Text.StringBuilder();
        while (true)
        {
            try
            {
                Parser.ParseAll(source + closers);
                return closers.ToString();
            }
            catch (ParseException e)
            {
                if (e.Missing is not { } closer || closers.Length > 1000) return null;
                closers.Append(closer);
            }
        }
    }
}
