namespace Lispish;

/// <summary>
/// Keeps source text so that errors can show it. A file's text is kept with its number. Other text, such as each REPL
/// entry, is numbered too, and only the latest are kept: a position in text that has been dropped finds nothing,
/// never some other text.
/// </summary>
public static class SourceStore
{
    public const int MaxEntries = 500;
    internal const int MaxEntryChars = 4_000_000; // in all, though the latest is kept however long it is

    // What is kept, which a test process raises: its tests add text side by side, far more of it than any one program.
    internal static (int Entries, int Chars) Limits = (MaxEntries, MaxEntryChars);

    private static readonly Dictionary<int, SourceText> Entries = [];
    private static int _latest, _oldest = 1, _chars;

    /// <summary>Keeps text that is in no file, giving the number to read it with, or 0 when numbers have run out.</summary>
    public static int Add(string text, string? name) => Add(new SourceText(name, text));

    private static int Add(SourceText source)
    {
        var text = source.Text;
        lock (Entries)
        {
            if (_latest >= SourcePosition.MaxEntry) return 0;
            Entries.Add(++_latest, source);
            _chars += text.Length;
            while (_oldest < _latest && (Entries.Count > Limits.Entries || _chars > Limits.Chars))
                if (Entries.Remove(_oldest++, out var dropped)) _chars -= dropped.Text.Length;
            return _latest;
        }
    }

    private static Tuple<SourceText, IReadOnlyList<SExprBase>>? _read;

    // The forms of a kept text, for the errors that ask for what is around them. A check may explain many errors of one
    // long text, so those of the text last asked for are kept, and only those, as they are large.
    internal static IReadOnlyList<SExprBase> FormsOf(SourceText source)
    {
        var last = _read;
        if (ReferenceEquals(last?.Item1, source)) return last.Item2;
        var forms = SourceReading.ReadAll(source.Text);
        _read = Tuple.Create(source, forms);
        return forms;
    }

    // The source of the expression that starts at a position, for a fix to replace. Null if the source is not available,
    // or takes no fixes.
    internal static string? ExpressionAt(SourcePosition at) =>
        TextFrom(at) is var (source, start) && SourceReading.TakesFixes(source, start)
        && Parser.EndOfExpression(source, start) is { } end
            ? source.Text[start..end]
            : null;

    /// <summary>
    /// The source a position is in, and the offset of the position in it, where what is there is written at it and the
    /// text is still kept.
    /// </summary>
    internal static (SourceText Source, int Offset)? TextFrom(SourcePosition at) =>
        !at.IsHeldInString && Find(at) is { } source && Fix.OffsetOf(source.Text, at) is { } offset
            ? (source, offset)
            : null;

    /// <summary>The text a position is in, if it is still kept.</summary>
    public static SourceText? Find(SourcePosition at)
    {
        if (at.Entry is var entry and > 0)
            lock (Entries)
                return Entries.GetValueOrDefault(entry);
        return at.FileSource;
    }

    /// <summary>
    /// Parses text that is in no file, keeping it. Text that does not parse goes with the exception instead, so that
    /// the lines of an unfinished REPL entry do not push out older text.
    /// </summary>
    public static IReadOnlyList<SExprBase> Parse(string text, string? name = null)
    {
        // The number is wanted while parsing, so the text is kept first and dropped again if it does not parse.
        var source = new SourceText(name, text);
        var entry = Add(source);
        try
        {
            return SourceReading.ReadAll(text, 0, entry);
        }
        catch (ParseException e)
        {
            Remove(entry);
            e.Code = source;
            throw;
        }
    }

    private static void Remove(int entry)
    {
        lock (Entries)
            if (Entries.Remove(entry, out var dropped)) _chars -= dropped.Text.Length;
    }
}
