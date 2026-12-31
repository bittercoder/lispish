using System.Globalization;

namespace Lispish;

// Charts of data frames: f/bar, f/line, f/scatter and f/histogram. What they are given is checked and gathered here,
// and FrameChart draws it.
public sealed partial class Evaluator
{
    private const int MaxChartCategories = 100;
    private const int MaxChartPoints = 5000;
    private const int MaxBins = 200;
    private const int PlainRows = 20;

    private void DefineFrameCharts()
    {
        DefineBuiltin("%frame-bar",
            args => Chart(FrameChart.Kind.Bar, args[0], args[1]),
            signature: ["frame", "options"], doc: "The bundle of a bar chart.");
        DefineBuiltin("%frame-line",
            args => Chart(FrameChart.Kind.Line, args[0], args[1]),
            signature: ["frame", "options"], doc: "The bundle of a line chart.");
        DefineBuiltin("%frame-scatter",
            args => Chart(FrameChart.Kind.Scatter, args[0], args[1]),
            signature: ["frame", "options"], doc: "The bundle of a scatter chart.");
        DefineBuiltin("%frame-histogram",
            args => Histogram(args[0], args[1], args[2]),
            signature: ["frame", "column", "options"], doc: "The bundle of a histogram.");
    }

    private FrameValue ChartData(string function, SExprBase value) =>
        AsFrame(function, value is LazyFrameValue plan ? Execute(Optimize(plan.Plan), null) : value);

    private SExprBase Chart(FrameChart.Kind kind, SExprBase value, SExprBase written)
    {
        var function = "f/" + kind.ToString().ToLowerInvariant();
        var frame = ChartData(function, value);
        var options = Options(function, written, 1, "x", "y", "series", "title", "width", "height", "theme");

        (FrameColumn Column, int Argument) Required(string name)
        {
            if (!options.TryGetValue(name, out var given))
                throw About($"{function}: there is no :{name}, which says what column to put on the {name} axis",
                    Spot.Arg(0), $"Missing :{name}", $"no :{name} is given for this",
                    $"Name a column after :{name}, such as :{name} :{Likely(frame, name)}.");
            return (Column(function, frame, given.Value, given.Argument), given.Argument);
        }

        var (x, xArgument) = Required("x");
        var (y, yArgument) = Required("y");
        FrameColumn? series = options.TryGetValue("series", out var by)
            ? Column(function, frame, by.Value, by.Argument)
            : null;

        RequireNumbers(function, frame, y, "y", yArgument);
        var dates = x.Type == FrameType.Date && kind != FrameChart.Kind.Bar;
        var scale = kind == FrameChart.Kind.Bar ? FrameChart.Scale.Category
            : dates ? FrameChart.Scale.Date
            : x.Type.IsNumeric() ? FrameChart.Scale.Number
            : FrameChart.Scale.Category;
        if (kind == FrameChart.Kind.Scatter && scale == FrameChart.Scale.Category && HasValues(x))
            throw About($"{function}: :x is a column of numbers or dates, but :{x.Name} is a column of {x.Type.Name()}",
                Spot.Arg(xArgument), "Wrong type of column", $":{x.Name} holds {x.Type.Name()}",
                $"To compare amounts between names, use f/bar with :x :{x.Name}.");

        var all = new List<FrameChart.Series>();
        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        var categories = new List<string>();
        var places = new Dictionary<string, int>(StringComparer.Ordinal);
        var seen = new HashSet<(int, double)>();
        var points = 0;
        if (series is null) all.Add(new FrameChart.Series(y.Name, []));

        for (var row = 0; row < frame.Height; row++)
        {
            if (x.IsMissing(row)) continue;
            var number = y.IsMissing(row) ? double.NaN : ChartNumber(y[row]);
            var missing = !double.IsFinite(number);
            // A line shows where a value is missing. Bars and points have nothing to draw.
            if (missing && kind != FrameChart.Kind.Line) continue;

            var s = 0;
            if (series is not null)
            {
                var name = series.IsMissing(row) ? "nil" : FrameDisplay.CellText(series[row]);
                if (!names.TryGetValue(name, out s))
                {
                    names[name] = s = all.Count;
                    all.Add(new FrameChart.Series(name, []));
                }
            }

            var text = FrameDisplay.CellText(x[row]);
            double at;
            if (scale == FrameChart.Scale.Category)
            {
                if (!places.TryGetValue(text, out var place))
                {
                    places[text] = place = categories.Count;
                    categories.Add(text);
                }

                at = place;
            }
            else at = dates ? ChartDate(x[row]) : ChartNumber(x[row]);

            if (!double.IsFinite(at)) continue;
            if (kind != FrameChart.Kind.Scatter && !seen.Add((s, at)))
                throw About(
                    $"{function}: :{x.Name} has {Blame.Shown(x[row])} in more than one row"
                    + (series is null ? "" : $" of the same :{series.Name}") + ", and each needs one value",
                    Spot.Arg(xArgument), "More than one value", $"{Blame.Shown(x[row])} is in more than one row",
                    "Summarise the rows first, such as with (f/agg (f/group-by t "
                    + $":{x.Name}{(series is null ? "" : " :" + series.Name)}) :{y.Name} (sum :{y.Name}))"
                    + (series is null ? $", or give :series to draw a {Noun(kind)} for each group." : "."));

            all[s].Points.Add(new FrameChart.Point(at, missing ? double.NaN : number, text,
                missing ? "nil" : FrameDisplay.CellText(y[row])));
            points++;
        }

        if (all.Count > FrameChart.MaxSeries)
            throw About(
                $"{function}: a chart shows at most {FrameChart.MaxSeries} series, but :{series!.Name} has {all.Count} different values",
                Spot.Arg(by.Argument), "Too many series", $"{all.Count} different values",
                $"Keep some with f/where, or group the small ones into one value of :{series.Name} with f/with.");
        if (kind == FrameChart.Kind.Bar && categories.Count > MaxChartCategories)
            throw About(
                $"{function}: a bar chart shows at most {MaxChartCategories} bars along :x, but :{x.Name} has {categories.Count} different values",
                Spot.Arg(xArgument), "Too many bars", $"{categories.Count} different values",
                $"Keep the largest, such as with (f/head (f/sort-by t (desc :{y.Name})) 20). For how values are spread, use f/histogram.");
        if (points > MaxChartPoints)
            throw About(
                $"{function}: a chart shows at most {Thousands(MaxChartPoints)} points, but was given {Thousands(points)} rows to plot",
                Spot.Arg(0), "Too many points", $"{Thousands(points)} rows",
                "Summarise the rows with f/group-by and f/agg, or show part of them with f/head or f/where.");

        // A line runs from left to right. Categories keep the order of their rows.
        if (kind == FrameChart.Kind.Line && scale != FrameChart.Scale.Category)
            foreach (var one in all)
                one.Points.Sort((a, b) => a.X.CompareTo(b.X));

        var plot = new FrameChart.Plot(kind, scale, all)
        {
            Categories = categories, XName = x.Name, YName = y.Name, WholeY = y.Type == FrameType.Int
        };
        var description = $"{Noun(kind)} chart of {y.Name} by {x.Name}" + (series is null ? "" : $" and {series.Name}");
        var shown = new[] { x, series, y }.OfType<FrameColumn>().Distinct().ToArray();
        return Bundle(function, plot, options, description, new FrameValue([.. shown], frame.Height));
    }

    // A column to name in a hint: for y one of numbers, and for x one of anything else.
    private static string Likely(FrameValue frame, string axis) =>
        (frame.Columns.FirstOrDefault(c => c.Type.IsNumeric() == (axis == "y")) ?? frame.Columns.FirstOrDefault())?.Name
        ?? "units";

    private SExprBase Histogram(SExprBase value, SExprBase name, SExprBase written)
    {
        const string function = "f/histogram";
        var frame = ChartData(function, value);
        var column = Column(function, frame, name, 1);
        var options = Options(function, written, 2, "bins", "title", "width", "height", "theme");
        RequireNumbers(function, frame, column, "the column", 1);

        var values = new List<double>(column.Length);
        for (var row = 0; row < column.Length; row++)
            if (!column.IsMissing(row) && ChartNumber(column[row]) is var number && double.IsFinite(number))
                values.Add(number);

        int? bins = null;
        if (options.TryGetValue("bins", out var given))
            bins = given.Value is IntValue { Value: > 0 and <= MaxBins } count
                ? (int)count.Value
                : throw About($"{function}: :bins is a number of bins from 1 to {MaxBins}, but was given {Blame.Shown(given.Value)}",
                    Spot.Arg(given.Argument), "Bad number of bins",
                    given.Value is IntValue ? $"this is not from 1 to {MaxBins}" : $"this is {Blame.Describe(given.Value)}",
                    "Give a whole number, such as :bins 10.");

        var (starts, width, counts) = Binned(values, bins, column.Type == FrameType.Int);
        var points = new List<FrameChart.Point>(counts.Length);
        for (var i = 0; i < counts.Length; i++)
        {
            var from = starts + i * width;
            points.Add(new FrameChart.Point(from + width / 2, counts[i], $"{Bound(from)} to {Bound(from + width)}",
                counts[i].ToString(CultureInfo.InvariantCulture)));
        }

        var plot = new FrameChart.Plot(FrameChart.Kind.Histogram, FrameChart.Scale.Number,
            [new FrameChart.Series(column.Name, points)]) { XName = column.Name, YName = "count", WholeY = true };
        var table = new FrameValue([
            FrameColumn.Doubles("from", [.. Enumerable.Range(0, counts.Length).Select(i => Rounded(starts + i * width))], null),
            FrameColumn.Doubles("to", [.. Enumerable.Range(0, counts.Length).Select(i => Rounded(starts + (i + 1) * width))], null),
            FrameColumn.Ints("count", counts, null)
        ], counts.Length);
        return Bundle(function, plot, options, $"histogram of {column.Name}", table);
    }

    // Bins of one round width that take in every value: where the first starts, the width, and how many are in each. A
    // value on the edge of two is in the one above, but the largest is in the last.
    private static (double Start, double Width, long[] Counts) Binned(List<double> values, int? asked, bool whole)
    {
        if (values.Count == 0) return (0, 1, []);
        var (low, high) = (values.Min(), values.Max());
        double start, width;
        int count;
        if (high <= low)
            (start, width, count) = (low - 0.5, 1, 1);
        else if (asked is { } bins)
            (start, width, count) = (low, (high - low) / bins, bins);
        else
        {
            // Sturges' rule for how many, then the round width nearest that.
            var wanted = (int)Math.Ceiling(Math.Log2(values.Count)) + 1;
            width = FrameChart.NiceStep((high - low) / wanted, whole);
            start = Math.Floor(low / width) * width;
            count = Math.Max(1, (int)Math.Ceiling((high - start) / width - 1e-9));
        }

        var counts = new long[count];
        foreach (var value in values)
            counts[Math.Clamp((int)Math.Floor((value - start) / width + 1e-9), 0, count - 1)]++;
        return (start, width, counts);
    }

    // Without the noise that adding widths leaves in the last places.
    private static double Rounded(double value) =>
        value == 0 ? 0 : double.Parse(value.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string Bound(double value) => Rounded(value).ToString(CultureInfo.InvariantCulture);

    private MapValue Bundle(string function, FrameChart.Plot plot,
        Dictionary<string, (SExprBase Value, int Argument)> options, string description, FrameValue table)
    {
        string? title = null, theme = null;
        if (options.TryGetValue("title", out var named))
            title = named.Value switch
            {
                StringValue text => text.Value,
                NilValue => null,
                var other => throw About($"{function}: :title is a string, but was given {Blame.Shown(other)}",
                    Spot.Arg(named.Argument), "Bad title", $"this is {Blame.Describe(other)}",
                    "Give text, such as :title \"Sales by region\".")
            };
        if (options.TryGetValue("theme", out var themed))
            theme = themed.Value switch
            {
                KeywordValue { Name: "light" or "dark" } keyword => keyword.Name,
                NilValue => null,
                var other => throw About($"{function}: :theme is :light or :dark, but was given {Blame.Shown(other)}",
                    Spot.Arg(themed.Argument), "Unknown theme", "this is not a theme",
                    "Give :theme :light or :theme :dark, or leave it out to follow the page.")
            };

        int? Pixels(string option, int least)
        {
            if (!options.TryGetValue(option, out var size)) return null;
            return size.Value switch
            {
                NilValue => null,
                IntValue { Value: var n } when n >= least && n <= 4000 => (int)n,
                var other => throw About(
                    $"{function}: :{option} is a number of pixels from {least} to 4,000, but was given {Blame.Shown(other)}",
                    Spot.Arg(size.Argument), $"Bad {option}",
                    other is IntValue ? $"this is not from {least} to 4,000" : $"this is {Blame.Describe(other)}",
                    $"Give a whole number, such as :{option} {(option == "width" ? 640 : 360)}.")
            };
        }

        plot = plot with
        {
            Title = title, Theme = theme, Width = Pixels("width", 200) ?? 640, Height = Pixels("height", 150),
            Description = title is { Length: > 0 } ? $"{title}: {description}" : description
        };
        var plain = (title is { Length: > 0 } ? title + "\n" : "") + description + "\n"
            + FrameDisplay.Text(table, PlainRows);

        var bundle = MapValue.Empty.Items.ToBuilder();
        bundle[new StringValue("text/plain")] = new StringValue(plain);
        bundle[new StringValue("image/svg+xml")] = new StringValue(FrameChart.Draw(plot));
        return new MapValue(bundle.ToImmutable());
    }

    private static void RequireNumbers(string function, FrameValue frame, FrameColumn column, string what, int argument)
    {
        if (column.Type.IsNumeric() || !HasValues(column)) return;
        var numeric = frame.Columns.Where(c => c.Type.IsNumeric()).Select(c => ":" + c.Name).ToList();
        var subject = what == "the column" ? "it needs" : $":{what} needs";
        throw About($"{function}: {subject} a column of numbers, but :{column.Name} is a column of {column.Type.Name()}",
            Spot.Arg(argument), "Wrong type of column", $":{column.Name} holds {column.Type.Name()}",
            numeric.Count > 0
                ? $"The columns of numbers are {Suggest.Join(numeric, "and")}."
                : "The frame has no column of numbers. Make one with f/with, or count the rows with f/group-by and f/agg.");
    }

    // A column that holds nothing but missing values has no type to object to.
    private static bool HasValues(FrameColumn column)
    {
        for (var row = 0; row < column.Length; row++)
            if (!column.IsMissing(row)) return true;
        return false;
    }

    // What no axis can reach is as good as missing: NaN, the infinities, and what is so near them that the difference of
    // two overflows.
    private static double ChartNumber(SExprBase value) => value switch
    {
        IntValue i => i.Value,
        DoubleValue d when Math.Abs(d.Value) < 1e300 => d.Value,
        DecimalValue m => (double)m.Value,
        _ => double.NaN
    };

    private static double ChartDate(SExprBase value) => value switch
    {
        DotNetObject { Value: DateOnly day } => day.ToDateTime(default).Ticks,
        DotNetObject { Value: DateTime time } => time.Ticks,
        _ => double.NaN
    };

    private static string Noun(FrameChart.Kind kind) => kind.ToString().ToLowerInvariant();

    private static string Thousands(int number) => number.ToString("N0", CultureInfo.InvariantCulture);
}
