using System.Globalization;
using System.Text;
using Lispish.Terminal;

namespace Lispish;

/// <summary>
/// A chart as SVG: what is plotted is in a <see cref="Plot"/>, which <see cref="Draw"/> lays out. It writes only what
/// the terminal's own rasteriser draws (no style sheet or transform), with literal colours, and names the dark colour of
/// each so that a page in the dark theme can change them.
/// </summary>
internal static class FrameChart
{
    public enum Kind { Bar, Line, Scatter, Histogram }

    /// <summary>What the places along an axis are.</summary>
    public enum Scale { Category, Number, Date }

    /// <summary>A point of a series. X is a number, the ticks of a date, or the place of a category.</summary>
    public readonly record struct Point(double X, double Y, string XText, string YText);

    public sealed record Series(string Name, List<Point> Points);

    public sealed record Plot(Kind Kind, Scale XScale, List<Series> Series)
    {
        /// <summary>The names of the places along a category axis, in order.</summary>
        public List<string> Categories { get; init; } = [];

        public required string XName { get; init; }
        public required string YName { get; init; }
        public string? Title { get; init; }
        public string Description { get; init; } = "";
        public int Width { get; init; } = 640;
        public int? Height { get; init; }

        /// <summary>light, dark, or null to follow the page.</summary>
        public string? Theme { get; init; }

        /// <summary>Whether y values are whole numbers, so that ticks are too.</summary>
        public bool WholeY { get; init; }
    }

    private sealed record Colours(string Surface, string Ink, string Muted, string Grid, string Axis, string[] Series);

    // The order of the series colours is what keeps neighbours apart for colour-blind readers, so it is never changed.
    private static readonly Colours Light = new("#ffffff", "#191919", "#666666", "#e7e7e7", "#c2c2c2",
        ["#257de0", "#f47230", "#00b894", "#f2a600", "#ee7fac", "#008a17", "#6a4ce2", "#ec4647"]);

    private static readonly Colours Dark = new("#191919", "#efefef", "#9c9c9c", "#303030", "#474747",
        ["#338ced", "#e76624", "#00a888", "#d28e05", "#e24d8b", "#0aac23", "#9887ef", "#eb6263"]);

    public const int MaxSeries = 8;

    private const double TickSize = 11, LabelSize = 12, TitleSize = 14;
    private const double BarThickness = 24, Gap = 2;

    public static string Draw(Plot plot)
    {
        var svg = new Writer(plot.Theme == "dark" ? Dark : Light);
        var horizontal = plot.Kind == Kind.Bar && NeedsSideways(plot);
        var colours = svg.Colours;

        var height = plot.Height ?? (horizontal
            ? Math.Max(360, 90 + plot.Categories.Count * RowHeight(plot))
            : 360);
        double width = plot.Width;

        // ---- the values along the value axis

        var values = plot.Series.SelectMany(s => s.Points).Select(p => p.Y).Where(double.IsFinite).ToList();
        var fromZero = plot.Kind is Kind.Bar or Kind.Histogram;
        var (low, high) = values.Count == 0 ? (0.0, 1.0) : (values.Min(), values.Max());
        if (fromZero) (low, high) = (Math.Min(low, 0), Math.Max(high, 0));
        var y = Ticks(low, high, plot.WholeY);
        var yLabels = y.Values.Select(v => Number(v, y.Step, y.Largest)).ToList();

        // ---- the room around the plot

        var top = 10.0;
        var titleAt = 0.0;
        if (!string.IsNullOrEmpty(plot.Title)) { titleAt = top + TitleSize; top += TitleSize + 10; }
        var legend = plot.Series.Count > 1 ? Legend(plot, width - 24) : [];
        var legendAt = top + 10;
        top += legend.Count == 0 ? 0 : (legend.Max(l => l.Row) + 1) * 18 + 4;
        var yNameAt = top + LabelSize;
        top += LabelSize + 12;

        // A page's font may be a little wider than the one measured with.
        var categoryWidth = horizontal
            ? Math.Min(width * 0.35, plot.Categories.Select(c => Measure(c, TickSize) * 1.1).DefaultIfEmpty(0).Max())
            : 0;
        var left = 12 + (horizontal ? categoryWidth : yLabels.Max(l => Measure(l, TickSize))) + 8;
        var bottom = horizontal ? 44.0 : 46.0;

        var ends = EndLabels(plot);
        var right = ends.Count > 0 ? ends.Max(e => Measure(e, TickSize)) + 14
            : horizontal && plot.Series.Count == 1
                ? Math.Max(24, plot.Series[0].Points.Select(p => Measure(p.YText, TickSize) * 1.1 + 10).DefaultIfEmpty(0).Max())
                : 24;
        var plotWidth = Math.Max(40, width - left - right);
        var plotHeight = Math.Max(40, height - top - bottom);
        var baseline = top + plotHeight;

        double Along(double value) => horizontal
            ? left + (value - y.Low) / (y.High - y.Low) * plotWidth
            : baseline - (value - y.Low) / (y.High - y.Low) * plotHeight;

        // ---- the frame of the chart

        svg.Open(width, height, plot);
        svg.Rect(0, 0, width, height, colours.Surface);
        if (titleAt > 0) svg.Text(12, titleAt, TitleSize, colours.Ink, Cut(plot.Title!, TitleSize, width - 24));
        foreach (var (index, x, row) in legend)
        {
            svg.Key(plot.Kind, index, 12 + x, legendAt + row * 18 - 4);
            svg.Text(12 + x + 16, legendAt + row * 18, TickSize, colours.Muted, Cut(plot.Series[index].Name, TickSize, 160));
        }

        svg.Text(12, yNameAt, LabelSize, colours.Muted, Cut(horizontal ? plot.XName : plot.YName, LabelSize, width - 24));
        svg.Text(left + plotWidth / 2, height - 10, LabelSize, colours.Muted,
            Cut(horizontal ? plot.YName : plot.XName, LabelSize, plotWidth), "middle");

        for (var i = 0; i < y.Values.Count; i++)
        {
            var at = Along(y.Values[i]);
            var colour = y.Values[i] == 0 && fromZero ? colours.Axis : colours.Grid;
            if (horizontal)
            {
                svg.Line(at, top, at, baseline, colour);
                svg.Text(at, baseline + 16, TickSize, colours.Muted, yLabels[i], "middle");
            }
            else
            {
                svg.Line(left, at, left + plotWidth, at, colour);
                svg.Text(left - 8, at + 4, TickSize, colours.Muted, yLabels[i], "end");
            }
        }

        if (plot.Kind == Kind.Bar) Bars(svg, plot, horizontal, left, top, plotWidth, plotHeight, Along);
        else
        {
            if (!fromZero) svg.Line(left, baseline, left + plotWidth, baseline, colours.Axis);
            var xs = plot.Series.SelectMany(s => s.Points).Select(p => p.X).ToList();
            var x = XAxis(plot, xs, plotWidth);
            double Across(double value) => x.High <= x.Low
                ? left + plotWidth / 2
                : left + (value - x.Low) / (x.High - x.Low) * plotWidth;

            var last = double.NegativeInfinity;
            foreach (var (value, label) in x.Ticks)
            {
                var at = Across(value);
                var half = Measure(label, TickSize) / 2;
                if (at - half < last + 8) continue;
                last = at + half;
                svg.Text(Math.Min(at, width - half - 2), baseline + 16, TickSize, colours.Muted, label, "middle");
            }

            if (plot.Kind == Kind.Histogram) Columns(svg, plot, Across, Along);
            else if (plot.Kind == Kind.Line) Lines(svg, plot, Across, Along, ends);
            else Points(svg, plot, Across, Along);
        }

        if (values.Count == 0)
            svg.Text(left + plotWidth / 2, top + plotHeight / 2, LabelSize, colours.Muted, "no rows to plot", "middle");

        return svg.Close();
    }

    // ---- bars

    private static int RowHeight(Plot plot) => Math.Max(28, plot.Series.Count * 10 + 10);

    // Bars lie on their side where the names of the categories do not fit side by side.
    private static bool NeedsSideways(Plot plot)
    {
        if (plot.Categories.Count == 0) return false;
        var band = (plot.Width - 80.0) / plot.Categories.Count;
        return plot.Categories.Max(c => Measure(c, TickSize)) > band - 6 || plot.Series.Count * 8 > band * 0.85;
    }

    private static void Bars(Writer svg, Plot plot, bool horizontal, double left, double top, double width, double height,
        Func<double, double> along)
    {
        var count = plot.Categories.Count;
        if (count == 0) return;
        var band = (horizontal ? height : width) / count;
        var series = plot.Series.Count;
        var thick = Math.Clamp((band * 0.8 - Gap * (series - 1)) / series, 1, BarThickness);
        var group = thick * series + Gap * (series - 1);
        var zero = along(0);
        var labelled = series == 1 && count <= 20;

        for (var c = 0; c < count; c++)
        {
            var centre = (horizontal ? top : left) + band * (c + 0.5);
            var name = plot.Categories[c];
            if (horizontal)
                svg.Text(left - 8, centre + 4, TickSize, svg.Colours.Muted, Cut(name, TickSize, (left - 20) * 1.1), "end");
            else
                svg.Text(centre, top + height + 16, TickSize, svg.Colours.Muted, Cut(name, TickSize, band - 4), "middle");
        }

        for (var s = 0; s < series; s++)
            foreach (var point in plot.Series[s].Points)
            {
                var start = (horizontal ? top : left) + band * (point.X + 0.5) - group / 2 + s * (thick + Gap);
                var end = along(point.Y);
                var tip = Tip(plot, s, point);
                svg.Bar(start, thick, zero, end, horizontal, svg.Colours.Series[s], tip);

                if (!labelled) continue;
                if (horizontal)
                {
                    if (point.Y >= 0)
                        svg.Text(end + 5, start + thick / 2 + 4, TickSize, svg.Colours.Ink, point.YText);
                }
                else if (Measure(point.YText, TickSize) <= band - 2 && point.Y >= 0)
                    svg.Text(start + thick / 2, end - 5, TickSize, svg.Colours.Ink, point.YText, "middle");
            }
    }

    // The bins of a histogram, which touch, with a gap of the surface between them.
    private static void Columns(Writer svg, Plot plot, Func<double, double> across, Func<double, double> along)
    {
        var points = plot.Series[0].Points;
        // Each point is at the middle of its bin, and they are all of one width, which the first two tell.
        var zero = along(0);
        foreach (var point in points)
        {
            var from = across(point.X - BinWidth(points) / 2);
            var to = across(point.X + BinWidth(points) / 2);
            if (point.Y == 0) continue;
            var thick = Math.Max(1, to - from - Gap);
            svg.Bar(from + Gap / 2, thick, zero, along(point.Y), false, svg.Colours.Series[0],
                $"{plot.XName}: {point.XText}\n{plot.YName}: {point.YText}");
        }
    }

    private static double BinWidth(List<Point> points) => points.Count > 1 ? points[1].X - points[0].X : 1;

    // ---- lines and points

    // What is written at the end of each line, where there are few enough and they end far enough apart to read.
    private static List<string> EndLabels(Plot plot) =>
        plot.Kind == Kind.Line && plot.Series.Count is > 1 and <= 4
            ? [.. plot.Series.Select(s => Cut(s.Name, TickSize, 90))]
            : [];

    private static void Lines(Writer svg, Plot plot, Func<double, double> across, Func<double, double> along,
        List<string> ends)
    {
        var total = plot.Series.Sum(s => s.Points.Count);
        var taken = new List<double>();
        for (var s = 0; s < plot.Series.Count; s++)
        {
            var colour = svg.Colours.Series[s];
            var points = plot.Series[s].Points;
            // A missing value breaks the line, which a point that is not a number marks.
            var run = new List<(double X, double Y)>();
            void Flush()
            {
                if (run.Count > 1) svg.Path(run, colour);
                else if (run.Count == 1 && total > 30) svg.Dot(run[0].X, run[0].Y, 2, colour, null);
                run.Clear();
            }

            foreach (var point in points)
                if (double.IsNaN(point.Y)) Flush();
                else run.Add((across(point.X), along(point.Y)));
            Flush();

            foreach (var point in points)
            {
                if (double.IsNaN(point.Y)) continue;
                var (cx, cy) = (across(point.X), along(point.Y));
                if (total <= 30) svg.Dot(cx, cy, 4, colour, Tip(plot, s, point));
                else if (total <= 1000) svg.Target(cx, cy, Tip(plot, s, point));
            }

            if (ends.Count == 0 || points.LastOrDefault(p => !double.IsNaN(p.Y)) is not { XText: not null } end) continue;
            var at = along(end.Y) + 4;
            // Two names on top of each other read as neither, and the legend names both.
            if (taken.Any(other => Math.Abs(other - at) < 13)) continue;
            taken.Add(at);
            svg.Text(across(end.X) + 9, at, TickSize, svg.Colours.Muted, ends[s]);
        }
    }

    private static void Points(Writer svg, Plot plot, Func<double, double> across, Func<double, double> along)
    {
        for (var s = 0; s < plot.Series.Count; s++)
            foreach (var point in plot.Series[s].Points)
                svg.Marker(plot.Series.Count > 1 ? s : 0, across(point.X), along(point.Y), Tip(plot, s, point));
    }

    private static string Tip(Plot plot, int series, Point point) =>
        (plot.Series.Count > 1 ? plot.Series[series].Name + "\n" : "")
        + $"{plot.XName}: {point.XText}\n{plot.YName}: {point.YText}";

    // ---- the legend

    private static List<(int Index, double X, int Row)> Legend(Plot plot, double room)
    {
        var places = new List<(int, double, int)>();
        double x = 0;
        var row = 0;
        for (var i = 0; i < plot.Series.Count; i++)
        {
            var width = 16 + Math.Min(160, Measure(plot.Series[i].Name, TickSize)) + 16;
            if (x > 0 && x + width > room) { x = 0; row++; }
            places.Add((i, x, row));
            x += width;
        }

        return places;
    }

    // ---- axes

    private sealed record Axis(double Low, double High, double Step, List<double> Values)
    {
        public double Largest => Math.Max(Math.Abs(Low), Math.Abs(High));
    }

    // Round numbers that take in the values, about five of them.
    private static Axis Ticks(double low, double high, bool whole)
    {
        if (high <= low) (low, high) = low == 0 ? (0, 1) : (low - Math.Abs(low) / 2, high + Math.Abs(high) / 2);
        var step = NiceStep((high - low) / 5, whole);
        var first = Math.Floor(low / step + 1e-9);
        var last = Math.Ceiling(high / step - 1e-9);
        var values = new List<double>();
        for (var i = first; i <= last && values.Count < 50; i++) values.Add(i * step);
        return new Axis(values[0], values[^1], step, values);
    }

    /// <summary>The step of 1, 2, 2.5 or 5 times a power of ten that is at least as wide as asked.</summary>
    public static double NiceStep(double rough, bool whole)
    {
        var power = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.First(m => m * power >= rough * (1 - 1e-9)
            && (!whole || m * power >= 1 && m * power == Math.Floor(m * power))) * power;
        return whole ? Math.Max(1, step) : step;
    }

    /// <summary>A number on an axis: with no more places than the step has, and K, M or B where the axis is large.</summary>
    private static string Number(double value, double step, double largest)
    {
        var (divide, suffix) = largest >= 1e9 ? (1e9, "B") : largest >= 1e6 ? (1e6, "M") : largest >= 1e4 ? (1e3, "K") : (1.0, "");
        if (largest >= 1e15 || largest < 1e-4 && largest > 0) return value.ToString("0.###E+0", CultureInfo.InvariantCulture);
        if (value == 0) return "0";
        var small = step / divide;
        var places = 0;
        while (places < 6 && Math.Abs(small * Math.Pow(10, places) - Math.Round(small * Math.Pow(10, places))) > 1e-6) places++;
        return (value / divide).ToString("N" + places, CultureInfo.InvariantCulture) + suffix;
    }

    private sealed record XRange(double Low, double High, List<(double At, string Label)> Ticks);

    private static XRange XAxis(Plot plot, List<double> xs, double width)
    {
        if (plot.XScale == Scale.Category)
        {
            var count = Math.Max(1, plot.Categories.Count);
            var widest = plot.Categories.Select(c => Math.Min(90, Measure(c, TickSize))).DefaultIfEmpty(0).Max();
            var every = Math.Max(1, (int)Math.Ceiling((widest + 10) / (width / count)));
            return new XRange(-0.5, count - 0.5,
                [.. plot.Categories.Select((c, i) => ((double)i, Cut(c, TickSize, 90))).Where((_, i) => i % every == 0)]);
        }

        var (low, high) = xs.Count == 0 ? (0.0, 1.0) : (xs.Min(), xs.Max());
        if (plot.Kind == Kind.Histogram && xs.Count > 0)
        {
            var half = BinWidth(plot.Series[0].Points) / 2;
            (low, high) = (low - half, high + half);
            // The edges of the bins are what the axis is read by, or every few of them where there are many.
            var bins = plot.Series[0].Points.Count;
            var each = Math.Max(1, (int)Math.Ceiling(bins / 10.0));
            var largest = Math.Max(Math.Abs(low), Math.Abs(high));
            return new XRange(low, high, [.. Enumerable.Range(0, bins + 1).Where(i => i % each == 0)
                .Select(i => low + i * half * 2).Select(v => (v, Number(v, half * 2, largest)))]);
        }

        if (plot.XScale == Scale.Date)
        {
            if (high <= low) (low, high) = (low - TimeSpan.TicksPerDay, high + TimeSpan.TicksPerDay);
            return new XRange(low, high, DateTicks(low, high));
        }

        var axis = Ticks(low, high, false);
        return new XRange(axis.Low, axis.High, [.. axis.Values.Select(v => (v, Number(v, axis.Step, axis.Largest)))]);
    }

    private static List<(double, string)> DateTicks(double low, double high)
    {
        var (from, to) = (new DateTime((long)low), new DateTime((long)high));
        var span = to - from;
        var ticks = new List<(double, string)>();
        var invariant = CultureInfo.InvariantCulture;

        if (span.TotalDays > 45)
        {
            var months = (to.Year - from.Year) * 12 + to.Month - from.Month;
            var step = new[] { 1, 2, 3, 6, 12, 24, 60, 120, 240, 600, 1200 }.FirstOrDefault(s => months / s <= 6, 2400);
            var format = step >= 12 ? "yyyy" : "MMM yyyy";
            for (var m = (from.Year - 1) * 12 / step * step; m < 9999 * 12; m += step)
            {
                var at = new DateTime(m / 12 + 1, m % 12 + 1, 1);
                if (at > to) break;
                if (at >= from) ticks.Add((at.Ticks, at.ToString(format, invariant)));
            }
        }
        else
        {
            var rough = span.Ticks / 6;
            var step = new[]
            {
                TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30),
                TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
                TimeSpan.FromHours(1), TimeSpan.FromHours(3), TimeSpan.FromHours(6), TimeSpan.FromHours(12),
                TimeSpan.FromDays(1), TimeSpan.FromDays(2), TimeSpan.FromDays(7), TimeSpan.FromDays(14)
            }.FirstOrDefault(s => s.Ticks >= rough, TimeSpan.FromDays(14)).Ticks;
            var format = step >= TimeSpan.TicksPerDay ? "d MMM" : step >= TimeSpan.TicksPerMinute ? "HH:mm" : "HH:mm:ss";
            for (var at = (from.Ticks + step - 1) / step * step; at <= to.Ticks; at += step)
                ticks.Add((at, new DateTime(at).ToString(format, invariant)));
        }

        if (ticks.Count == 0) ticks.Add((from.Ticks, from.ToString("yyyy-MM-dd", invariant)));
        return ticks;
    }

    // ---- text

    private static double Measure(string text, double size) => VectorFont.Width(text, size);

    // The text, or as much of it as fits, with two full stops for the rest: the terminal's font is only ASCII.
    private static string Cut(string text, double size, double room)
    {
        if (Measure(text, size) <= room) return text;
        var length = text.Length;
        while (length > 1 && Measure(text[..length] + "..", size) > room) length--;
        if (char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length] + "..";
    }

    private static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                escaped.Append(c).Append(text[++i]);
            else if (c == '&') escaped.Append("&amp;");
            else if (c == '<') escaped.Append("&lt;");
            else if (c == '>') escaped.Append("&gt;");
            else if (c == '"') escaped.Append("&quot;");
            else if (c is '\n' or '\t') escaped.Append(c);
            // what XML cannot hold
            else if (c < ' ' || char.IsSurrogate(c) || c is '\uFFFE' or '\uFFFF') escaped.Append(' ');
            else escaped.Append(c);
        }

        return escaped.ToString();
    }

    // ---- writing

    private sealed class Writer(Colours colours)
    {
        private readonly StringBuilder _svg = new();

        public Colours Colours { get; } = colours;

        private static string N(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);

        public void Open(double width, double height, Plot plot)
        {
            _svg.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(width)}\" height=\"{N(height)}\" viewBox=\"0 0 {N(width)} {N(height)}\"")
                .Append(" font-family=\"system-ui, -apple-system, Segoe UI, sans-serif\"")
                .Append($" aria-label=\"{Escape(plot.Description)}\"");
            if (plot.Theme is null) _svg.Append($" data-lispish-dark=\"{DarkOf()}\"");
            // A page may give every svg a stroke, which only what says otherwise is free of.
            _svg.Append(">\n<g stroke=\"none\">\n");
        }

        // Each light colour with the dark one that takes its place.
        private static string DarkOf()
        {
            IEnumerable<string> All(Colours c) => [c.Surface, c.Ink, c.Muted, c.Grid, c.Axis, .. c.Series];
            return string.Join(' ', All(Light).Zip(All(Dark), (light, dark) => light + ":" + dark));
        }

        public string Close() => _svg.Append("</g>\n</svg>\n").ToString();

        private static string Titled(string element, string attributes, string? tip) => tip is null
            ? $"<{element} {attributes}/>\n"
            : $"<{element} {attributes}><title>{Escape(tip)}</title></{element}>\n";

        public void Rect(double x, double y, double width, double height, string fill, string? tip = null) =>
            _svg.Append(Titled("rect", $"x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(width)}\" height=\"{N(height)}\" fill=\"{fill}\"", tip));

        public void Line(double x1, double y1, double x2, double y2, string colour) => _svg.Append(
            $"<line x1=\"{N(x1)}\" y1=\"{N(y1)}\" x2=\"{N(x2)}\" y2=\"{N(y2)}\" stroke=\"{colour}\" stroke-width=\"1\"/>\n");

        public void Text(double x, double y, double size, string fill, string text, string? anchor = null) => _svg.Append(
            $"<text x=\"{N(x)}\" y=\"{N(y)}\" font-size=\"{N(size)}\" fill=\"{fill}\"{(anchor is null ? "" : $" text-anchor=\"{anchor}\"")}>{Escape(text)}</text>\n");

        public void Path(List<(double X, double Y)> points, string colour) => _svg.Append(
            $"<path d=\"M {string.Join(" L ", points.Select(p => N(p.X) + " " + N(p.Y)))}\" fill=\"none\" stroke=\"{colour}\" stroke-width=\"2\" stroke-linejoin=\"round\" stroke-linecap=\"round\"/>\n");

        // A bar from the baseline to its value, with the far end rounded. Across is where it starts and how thick it is.
        public void Bar(double start, double thick, double from, double to, bool horizontal, string fill, string tip)
        {
            var length = Math.Abs(to - from);
            var r = Math.Min(4, Math.Min(thick / 2, length));
            var sign = to < from ? -1 : 1;
            var k = r * 0.45; // how far the handles of a quarter circle are from the corner
            string P(double across, double along) => horizontal ? $"{N(along)} {N(across)}" : $"{N(across)} {N(along)}";
            var end = start + thick;
            var d = $"M {P(start, from)} L {P(start, to - sign * r)} C {P(start, to - sign * k)} {P(start + k, to)} {P(start + r, to)} "
                + $"L {P(end - r, to)} C {P(end - k, to)} {P(end, to - sign * k)} {P(end, to - sign * r)} L {P(end, from)} Z";
            _svg.Append(Titled("path", $"d=\"{d}\" fill=\"{fill}\"", tip));
        }

        public void Dot(double x, double y, double radius, string fill, string? tip) => _svg.Append(Titled("circle",
            $"cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"{N(radius)}\" fill=\"{fill}\" stroke=\"{Colours.Surface}\" stroke-width=\"{(radius > 2 ? 2 : 0)}\"", tip));

        // Something to hover over, which is bigger than what is seen.
        public void Target(double x, double y, string tip) =>
            _svg.Append(Titled("circle", $"cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"8\" fill=\"transparent\"", tip));

        // The marker of a series of a scatter chart, whose shape tells it apart where its colour does not.
        public void Marker(int series, double x, double y, string? tip)
        {
            var fill = $"fill=\"{Colours.Series[series]}\" stroke=\"{Colours.Surface}\" stroke-width=\"1.5\"";
            string Polygon(params (double X, double Y)[] corners) =>
                $"points=\"{string.Join(' ', corners.Select(c => N(x + c.X) + "," + N(y + c.Y)))}\" {fill}";
            _svg.Append(series switch
            {
                0 => Titled("circle", $"cx=\"{N(x)}\" cy=\"{N(y)}\" r=\"4.5\" {fill}", tip),
                1 => Titled("rect", $"x=\"{N(x - 4)}\" y=\"{N(y - 4)}\" width=\"8\" height=\"8\" {fill}", tip),
                2 => Titled("polygon", Polygon((0, -5.5), (5.5, 4), (-5.5, 4)), tip),
                3 => Titled("polygon", Polygon((0, -6), (6, 0), (0, 6), (-6, 0)), tip),
                4 => Titled("polygon", Polygon((-5.5, -4), (5.5, -4), (0, 5.5)), tip),
                5 => Titled("polygon", Polygon((-2, -5.5), (2, -5.5), (2, -2), (5.5, -2), (5.5, 2), (2, 2), (2, 5.5), (-2, 5.5), (-2, 2), (-5.5, 2), (-5.5, -2), (-2, -2)), tip),
                6 => Titled("polygon", Polygon((-6, 0), (-3, -5), (3, -5), (6, 0), (3, 5), (-3, 5)), tip),
                _ => Titled("polygon", Polygon((0, -6), (5.7, -1.9), (3.5, 4.9), (-3.5, 4.9), (-5.7, -1.9)), tip)
            });
        }

        // The sign of a series in the legend.
        public void Key(Kind kind, int series, double x, double y)
        {
            if (kind == Kind.Scatter) Marker(series, x + 5, y, null);
            else if (kind == Kind.Line) Rect(x, y - 1.5, 12, 3, Colours.Series[series]);
            else Rect(x, y - 5, 10, 10, Colours.Series[series]);
        }
    }
}
