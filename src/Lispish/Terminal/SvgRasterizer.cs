using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Lispish.Terminal;

/// <summary>
/// Draws the SVG that flow/->svg writes as a PNG, with no tool and no font file: rects (rounded), circles, ellipses, lines,
/// polygons, polylines, paths (M, L, H, V, C, Z, absolute or relative) filled and stroked with anti-aliasing, and text in a
/// built-in bitmap font. Colours are #rgb or #rrggbb, none, white, black or transparent, given as attributes. A document that
/// uses anything else (a style sheet, a transform, a gradient, an image) is not drawn, so that a tool can draw it instead.
/// </summary>
public sealed class SvgRasterizer(double scale = 2) : IImageRasterizer
{
    private const string MediaType = "image/svg+xml";
    private const int MaxPixels = 4_000_000;
    private const int MaxDepth = 64;

    private static readonly HashSet<string> Containers = ["svg", "g"];
    private static readonly HashSet<string> Shapes = ["rect", "circle", "ellipse", "line", "polygon", "polyline", "path", "text"];
    private static readonly HashSet<string> Ignored = ["title", "desc", "metadata"];

    public bool CanRasterize(string mediaType) => mediaType == MediaType;

    public byte[]? Rasterize(string mediaType, string data)
    {
        if (mediaType != MediaType) return null;
        try
        {
            using var reader = XmlReader.Create(new StringReader(data), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XDocument.Load(reader).Root;
            if (root is null || root.Name.LocalName != "svg" || Unsupported(root) || Size(root) is not var (w, h, ox, oy)) return null;
            // a big picture is drawn smaller rather than not at all
            var drawn = Math.Min(scale, Math.Sqrt(MaxPixels / (w * h)) * 0.99);
            if (drawn < 0.25) return null;
            var (width, height) = ((int)Math.Ceiling(w * drawn), (int)Math.Ceiling(h * drawn));
            if (width < 1 || height < 1) return null;
            var canvas = new Canvas(width, height);
            if (!Draw(root, canvas, new Transform(drawn, ox, oy), 0)) return null;
            return PngEncoder.Encode(width, height, canvas.ToRgba());
        }
        catch (Exception e) when (e is not (OutOfMemoryException or StackOverflowException))
        {
            return null; // not a document it can draw, whatever is wrong with it
        }
    }

    private readonly record struct Transform(double Scale, double OffsetX, double OffsetY)
    {
        public (double, double) At(double x, double y) => ((x - OffsetX) * Scale, (y - OffsetY) * Scale);
    }

    private static double? Number(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (text.EndsWith("px")) text = text[..^2];
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    private static double Attr(XElement e, string name, double fallback = 0) => Number((string?)e.Attribute(name)) ?? fallback;

    private static (double Width, double Height, double X, double Y)? Size(XElement root)
    {
        if ((string?)root.Attribute("viewBox") is { } box)
        {
            var parts = box.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(p => Number(p)).ToArray();
            if (parts.Length == 4 && parts.All(p => p is not null) && parts[2] > 0 && parts[3] > 0)
                return (parts[2]!.Value, parts[3]!.Value, parts[0]!.Value, parts[1]!.Value);
            return null;
        }

        return Number((string?)root.Attribute("width")) is > 0 and var w && Number((string?)root.Attribute("height")) is > 0 and var h
            ? (w, h, 0, 0)
            : null;
    }

    private static (float R, float G, float B, float A)? Colour(string? text, double opacity)
    {
        text = text?.Trim();
        if (text is null or "none" or "transparent") return null;
        float r, g, b;
        if (text is "white") (r, g, b) = (1, 1, 1);
        else if (text is "black") (r, g, b) = (0, 0, 0);
        else if (text.StartsWith('#') && text.Length is 4 or 7 && int.TryParse(text.Length == 4 ? string.Concat(text[1], text[1], text[2], text[2], text[3], text[3]) : text[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            (r, g, b) = (((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        else throw new FormatException($"colour {text}");
        return (r, g, b, (float)opacity);
    }

    private static bool Unsupported(XElement e) =>
        e.Attribute("transform") is not null || e.Attribute("style") is not null || e.Attribute("filter") is not null || e.Attribute("clip-path") is not null;

    private static bool Draw(XElement element, Canvas canvas, Transform t, int depth)
    {
        if (depth > MaxDepth) return false;
        foreach (var child in element.Elements())
        {
            var name = child.Name.LocalName;
            if (Ignored.Contains(name)) continue;
            if (Unsupported(child)) return false;
            if (Containers.Contains(name)) { if (!Draw(child, canvas, t, depth + 1)) return false; continue; }
            if (!Shapes.Contains(name)) return false;
            try { Paint(child, name, canvas, t); }
            catch (FormatException) { return false; }
        }

        return true;
    }

    private static void Paint(XElement e, string name, Canvas canvas, Transform t)
    {
        var opacity = Attr(e, "opacity", 1);
        if (name == "text")
        {
            Text(e, canvas, t, Colour((string?)e.Attribute("fill") ?? "black", Attr(e, "fill-opacity", 1) * opacity));
            return;
        }

        var contours = Contours(e, name, t, out var closed);
        var fill = name is "line" ? null : Colour((string?)e.Attribute("fill") ?? "black", Attr(e, "fill-opacity", 1) * opacity);
        if (fill is { } f) canvas.Fill(contours, f);
        if (Colour((string?)e.Attribute("stroke"), Attr(e, "stroke-opacity", 1) * opacity) is { } s)
            canvas.Fill(Stroke(contours, closed, Attr(e, "stroke-width", 1) * t.Scale), s);
    }

    private static List<(double X, double Y)[]> Contours(XElement e, string name, Transform t, out List<bool> closed)
    {
        var result = new List<(double, double)[]>();
        var flags = new List<bool>();
        void Add((double, double)[] points, bool isClosed) { result.Add(points.Select(p => t.At(p.Item1, p.Item2)).ToArray()); flags.Add(isClosed); }

        switch (name)
        {
            case "rect":
                Add(RoundedRect(Attr(e, "x"), Attr(e, "y"), Attr(e, "width"), Attr(e, "height"),
                    Math.Max(Attr(e, "rx", Attr(e, "ry")), 0), Math.Max(Attr(e, "ry", Attr(e, "rx")), 0)), true);
                break;
            case "circle":
                Add(Ellipse(Attr(e, "cx"), Attr(e, "cy"), Attr(e, "r"), Attr(e, "r")), true);
                break;
            case "ellipse":
                Add(Ellipse(Attr(e, "cx"), Attr(e, "cy"), Attr(e, "rx"), Attr(e, "ry")), true);
                break;
            case "line":
                Add([(Attr(e, "x1"), Attr(e, "y1")), (Attr(e, "x2"), Attr(e, "y2"))], false);
                break;
            case "polygon" or "polyline":
                var numbers = ((string?)e.Attribute("points") ?? "").Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Select(p => Number(p) ?? throw new FormatException("points")).ToArray();
                Add(Enumerable.Range(0, numbers.Length / 2).Select(i => (numbers[2 * i], numbers[2 * i + 1])).ToArray(), name == "polygon");
                break;
            case "path":
                foreach (var (points, isClosed) in PathData((string?)e.Attribute("d") ?? "")) Add(points, isClosed);
                break;
        }

        closed = flags;
        return result;
    }

    private static (double, double)[] RoundedRect(double x, double y, double w, double h, double rx, double ry)
    {
        rx = Math.Min(rx, w / 2);
        ry = Math.Min(ry, h / 2);
        if (rx <= 0 || ry <= 0) return [(x, y), (x + w, y), (x + w, y + h), (x, y + h)];
        var points = new List<(double, double)>();
        void Corner(double cx, double cy, double from)
        {
            for (var i = 0; i <= 8; i++)
            {
                var a = (from + 90.0 * i / 8) * Math.PI / 180;
                points.Add((cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)));
            }
        }

        Corner(x + w - rx, y + ry, 270);
        Corner(x + w - rx, y + h - ry, 0);
        Corner(x + rx, y + h - ry, 90);
        Corner(x + rx, y + ry, 180);
        return [.. points];
    }

    private static (double, double)[] Ellipse(double cx, double cy, double rx, double ry)
    {
        var n = Math.Clamp((int)(Math.Max(rx, ry) * 2), 24, 128);
        return Enumerable.Range(0, n).Select(i => (cx + rx * Math.Cos(2 * Math.PI * i / n), cy + ry * Math.Sin(2 * Math.PI * i / n))).ToArray();
    }

    private static IEnumerable<((double, double)[] Points, bool Closed)> PathData(string d)
    {
        var tokens = new List<string>();
        for (var i = 0; i < d.Length;)
        {
            var c = d[i];
            if (char.IsLetter(c)) { tokens.Add(c.ToString()); i++; }
            else if (char.IsWhiteSpace(c) || c == ',') i++;
            else
            {
                var start = i++;
                while (i < d.Length && (char.IsDigit(d[i]) || d[i] == '.' || ((d[i] == 'e' || d[i] == 'E') && i + 1 < d.Length) || ((d[i] == '-' || d[i] == '+') && char.ToLowerInvariant(d[i - 1]) == 'e'))) i++;
                tokens.Add(d[start..i]);
            }
        }

        var points = new List<(double, double)>();
        double x = 0, y = 0, startX = 0, startY = 0;
        var position = 0;
        var command = ' ';
        double Next() => position < tokens.Count && double.TryParse(tokens[position++], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : throw new FormatException("path");
        bool More() => position < tokens.Count && !char.IsLetter(tokens[position][0]);
        var done = new List<((double, double)[], bool)>();
        void Finish(bool closed) { if (points.Count > 0) done.Add(([.. points], closed)); points.Clear(); }

        while (position < tokens.Count)
        {
            if (char.IsLetter(tokens[position][0])) command = tokens[position++][0];
            else if (command == ' ') throw new FormatException("path");
            var relative = char.IsLower(command);
            var (ox, oy) = relative ? (x, y) : (0.0, 0.0);
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    Finish(false);
                    (x, y) = (ox + Next(), oy + Next());
                    (startX, startY) = (x, y);
                    points.Add((x, y));
                    command = relative ? 'l' : 'L';
                    break;
                case 'L':
                    do { (ox, oy) = relative ? (x, y) : (0.0, 0.0); (x, y) = (ox + Next(), oy + Next()); points.Add((x, y)); } while (More());
                    break;
                case 'H':
                    do { x = (relative ? x : 0) + Next(); points.Add((x, y)); } while (More());
                    break;
                case 'V':
                    do { y = (relative ? y : 0) + Next(); points.Add((x, y)); } while (More());
                    break;
                case 'C':
                    do
                    {
                        (ox, oy) = relative ? (x, y) : (0.0, 0.0);
                        var (x1, y1, x2, y2, x3, y3) = (ox + Next(), oy + Next(), ox + Next(), oy + Next(), ox + Next(), oy + Next());
                        for (var i = 1; i <= 20; i++)
                        {
                            var s = i / 20.0;
                            var u = 1 - s;
                            points.Add((u * u * u * x + 3 * u * u * s * x1 + 3 * u * s * s * x2 + s * s * s * x3,
                                u * u * u * y + 3 * u * u * s * y1 + 3 * u * s * s * y2 + s * s * s * y3));
                        }

                        (x, y) = (x3, y3);
                    } while (More());
                    break;
                case 'Z':
                    Finish(true);
                    (x, y) = (startX, startY);
                    points.Add((x, y));
                    break;
                default:
                    throw new FormatException($"path command {command}");
            }
        }

        Finish(false);
        return done;
    }

    /// <summary>The outline of a stroke as contours that all wind the same way, so that the non-zero rule joins them: a quad for each segment and a disc at each corner.</summary>
    private static List<(double X, double Y)[]> Stroke(List<(double X, double Y)[]> contours, List<bool> closed, double width)
    {
        var half = Math.Max(width, 0.5) / 2;
        var result = new List<(double, double)[]>();
        for (var c = 0; c < contours.Count; c++)
        {
            var points = contours[c];
            var count = closed[c] ? points.Length : points.Length - 1;
            for (var i = 0; i < count; i++)
            {
                var (x0, y0) = points[i];
                var (x1, y1) = points[(i + 1) % points.Length];
                var (dx, dy) = (x1 - x0, y1 - y0);
                var length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1e-9) continue;
                var (nx, ny) = (-dy / length * half, dx / length * half);
                result.Add(Oriented([(x0 + nx, y0 + ny), (x1 + nx, y1 + ny), (x1 - nx, y1 - ny), (x0 - nx, y0 - ny)]));
            }

            foreach (var (x, y) in points) result.Add(Oriented(Ellipse(x, y, half, half)));
        }

        return result;
    }

    private static (double, double)[] Oriented((double X, double Y)[] points)
    {
        double area = 0;
        for (var i = 0; i < points.Length; i++)
        {
            var (x0, y0) = points[i];
            var (x1, y1) = points[(i + 1) % points.Length];
            area += x0 * y1 - x1 * y0;
        }

        if (area < 0) Array.Reverse(points);
        return points;
    }

    private static void Text(XElement e, Canvas canvas, Transform t, (float R, float G, float B, float A)? colour)
    {
        if (colour is not { } c) return;
        var text = e.Value;
        var size = Attr(e, "font-size", 16);
        var cell = size / 10 * t.Scale;
        var total = text.Length * BitmapFont.Advance * cell;
        var (x, y) = t.At(Attr(e, "x"), Attr(e, "y"));
        x -= ((string?)e.Attribute("text-anchor")) switch { "middle" => total / 2, "end" => total, _ => 0 };
        var top = y - BitmapFont.Height * cell;
        var contours = new List<(double, double)[]>();
        for (var i = 0; i < text.Length; i++)
        {
            var rows = BitmapFont.Rows(text[i]);
            for (var row = 0; row < rows.Length; row++)
                for (var col = 0; col < rows[row].Length; col++)
                {
                    if (rows[row][col] != '#') continue;
                    var (x0, y0) = (x + (i * BitmapFont.Advance + col) * cell, top + row * cell);
                    contours.Add([(x0, y0), (x0 + cell, y0), (x0 + cell, y0 + cell), (x0, y0 + cell)]);
                }
        }

        canvas.Fill(contours, c);
    }
}
