using System.Globalization;
using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>What a program asked of a parser: which types to give columns, and whether to infer the others.</summary>
internal sealed record FrameReading(string Function, IReadOnlyDictionary<string, FrameType> Types, bool Infer);

/// <summary>
/// Makes a frame from cells that are text, as CSV, Markdown and HTML give them: each column is typed by what all of its
/// cells are. A cell is null where it is missing. An empty one is empty text in a column of text, and missing in any other.
/// </summary>
internal static partial class FrameText
{
    // No leading zeros or plus sign, so that a code such as 007 or +44 stays text.
    [GeneratedRegex(@"^-?(0|[1-9][0-9]*)$")]
    private static partial Regex Integer();

    [GeneratedRegex(@"^(-?((0|[1-9][0-9]*)(\.[0-9]*)?|\.[0-9]+)([eE][+-]?[0-9]+)?|NaN|-?Infinity)$")]
    private static partial Regex Real();

    private static readonly string[] TimeFormats =
    [
        "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"
    ];

    /// <summary>A frame of the cells, which are held by column. <paramref name="where"/> says where a row was written.</summary>
    public static FrameValue Frame(FrameReading reading, IReadOnlyList<string> names, IReadOnlyList<List<string?>> columns,
        int height, Func<int, string> where)
    {
        RequireColumns(reading, names);
        return new FrameValue(
            [.. names.Select((name, i) => Column(reading, name, columns[i], where))], height);
    }

    /// <summary>Says so where a type is given for a column that is not there.</summary>
    public static void RequireColumns(FrameReading reading, IReadOnlyList<string> names)
    {
        foreach (var name in reading.Types.Keys)
            if (!names.Contains(name))
            {
                var list = string.Join(" ", names.Select(n => ":" + n));
                throw EvalException.About($"{reading.Function}: there is no column :{name}; the columns are {list}",
                    new CallFault(Spot.Named("types", new MapKey(name)), "Unknown column", $"the data has no :{name} column")
                    {
                        Hint = Suggest.DidYouMeanKeyword(name, names)
                            ?? $"The columns are {list}."
                    });
            }
    }

    /// <summary>A column of the text of its cells, of the type it was given or that is inferred.</summary>
    public static FrameColumn Column(FrameReading reading, string name, IReadOnlyList<string?> cells, Func<int, string> where)
    {
        if (reading.Types.TryGetValue(name, out var type))
            return Typed(type, name, cells) ?? throw Wrong(reading, type, name, cells, where);
        if (!reading.Infer) return Text(name, cells);

        bool any = false, empty = false, ints = true, reals = true, bools = true, dates = true;
        foreach (var cell in cells)
        {
            if (cell is null) continue;
            var text = cell.AsSpan().Trim();
            if (cell.Length == 0)
            {
                empty = true;
                continue;
            }

            any = true;
            if (ints) ints = Integer().IsMatch(text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _);
            // While every cell is an int, each is a number too. A whole number too long for an int is an identifier, and as
            // a double it would lose digits.
            if (reals && !ints)
                reals = TryReal(text, out _) && (!Integer().IsMatch(text)
                    || long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _));
            if (bools) bools = bool.TryParse(text, out _);
            if (dates) dates = TryDate(text, out _, out _);
            if (!(ints || reals || bools || dates)) break;
        }

        if (!any) return empty ? Text(name, cells) : FrameColumn.Of(name, Enumerable.Repeat<SExprBase>(NilValue.Instance, cells.Count).ToList());
        var found = ints ? FrameType.Int : reals ? FrameType.Double : bools ? FrameType.Bool : dates ? FrameType.Date : FrameType.String;
        return Typed(found, name, cells)!;
    }

    private static bool TryReal(ReadOnlySpan<char> text, out double value)
    {
        value = 0;
        return Real().IsMatch(text)
               && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
               // 1e400 is too large to be a number, and so is text.
               && (double.IsFinite(value) || text is "NaN" or "Infinity" or "-Infinity");
    }

    private static bool TryDate(ReadOnlySpan<char> text, out DateTime value, out bool day)
    {
        value = default;
        day = false;
        if (text.Length < 10 || text[4] != '-' || text[7] != '-') return false;
        if (text.Length == 10)
        {
            day = true;
            return DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }

        return DateTime.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    private static FrameColumn Text(string name, IReadOnlyList<string?> cells)
    {
        var values = new string[cells.Count];
        bool[]? missing = null;
        for (var i = 0; i < values.Length; i++)
            if (cells[i] is { } cell) values[i] = cell;
            else (missing ??= new bool[values.Length])[i] = true;
        return FrameColumn.Strings(name, values, missing);
    }

    private delegate bool Reader<T>(ReadOnlySpan<char> text, out T value);

    // The cells as an array of one type, or null where one of them is not of it.
    private static (T[] Values, bool[]? Missing)? Read<T>(IReadOnlyList<string?> cells, Reader<T> read)
    {
        var values = new T[cells.Count];
        bool[]? missing = null;
        for (var i = 0; i < values.Length; i++)
            if (cells[i] is not { Length: > 0 } cell) (missing ??= new bool[values.Length])[i] = true;
            else if (!read(cell.AsSpan().Trim(), out values[i])) return null;
        return (values, missing);
    }

    private static FrameColumn? Typed(FrameType type, string name, IReadOnlyList<string?> cells)
    {
        switch (type)
        {
            case FrameType.Int:
                return Read(cells, (ReadOnlySpan<char> t, out long v) =>
                        long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v)) is { } ints
                    ? FrameColumn.Ints(name, ints.Values, ints.Missing)
                    : null;
            case FrameType.Double:
                return Read(cells, (ReadOnlySpan<char> t, out double v) =>
                        double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) is { } doubles
                    ? FrameColumn.Doubles(name, doubles.Values, doubles.Missing)
                    : null;
            case FrameType.Decimal:
                return Read(cells, (ReadOnlySpan<char> t, out decimal v) =>
                        decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) is { } decimals
                    ? FrameColumn.Decimals(name, decimals.Values, decimals.Missing)
                    : null;
            case FrameType.Bool:
                return Read(cells, (ReadOnlySpan<char> t, out bool v) => bool.TryParse(t, out v)) is { } bools
                    ? FrameColumn.Bools(name, bools.Values, bools.Missing)
                    : null;
            case FrameType.Date:
                var days = true;
                return Read(cells, (ReadOnlySpan<char> t, out DateTime v) =>
                {
                    if (!TryDate(t, out v, out var day)) return false;
                    days &= day;
                    return true;
                }) is { } dates
                    ? FrameColumn.Dates(name, dates.Values, dates.Missing, days)
                    : null;
            default:
                return Text(name, cells);
        }
    }

    private static EvalException Wrong(FrameReading reading, FrameType type, string name, IReadOnlyList<string?> cells,
        Func<int, string> where)
    {
        var row = 0;
        while (row < cells.Count - 1 && Typed(type, name, [cells[row]]) is not null) row++;
        var cell = new StringValue(cells[row]!).ToSyntax();
        var wanted = type.Name();
        return EvalException.About(
            $"{reading.Function}: {where(row)}, column :{name}: {cell} is not of type :{wanted}",
            new CallFault(Spot.Arg(0), "Value of the wrong type", $"{where(row)} of the data has {cell}")
            {
                Also = [(Spot.Named("types", name), $":{name} is read as :{wanted} because of this")],
                Hint = $"Correct that value, or leave :{name} out of :types."
            });
    }

    /// <summary>
    /// The names of columns as a file wrote them, made into names a frame can have: an empty one is column and its
    /// position, and one that is already taken has a number put after it.
    /// </summary>
    public static List<string> Names(IEnumerable<string?> written)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var last = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var each in written)
        {
            var name = each?.Trim() is { Length: > 0 } trimmed ? trimmed : $"column{names.Count + 1}";
            if (!taken.Add(name))
            {
                var number = last.GetValueOrDefault(name, 1);
                string next;
                do next = $"{name}_{++number}"; while (!taken.Add(next));
                last[name] = number;
                name = next;
            }

            names.Add(name);
        }

        return names;
    }

    /// <summary>The text of a cell as a file is written, the same in every culture, or null where it is missing.</summary>
    public static string? Write(SExprBase value) => value switch
    {
        NilValue => null,
        StringValue text => text.Value,
        IntValue number => number.Value.ToString(CultureInfo.InvariantCulture),
        DoubleValue number => Write(number.Value),
        DecimalValue number => number.Value.ToString(CultureInfo.InvariantCulture),
        BooleanValue flag => flag.Value ? "true" : "false",
        DotNetObject { Value: DateOnly day } => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DotNetObject { Value: DateTime time } => time.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        _ => value.ToSyntax()
    };

    // With a point where it is whole, so that it is read as a double again.
    private static string Write(double number)
    {
        var text = number.ToString("R", CultureInfo.InvariantCulture);
        return double.IsFinite(number) && !text.AsSpan().ContainsAny('.', 'E') ? text + ".0" : text;
    }
}
