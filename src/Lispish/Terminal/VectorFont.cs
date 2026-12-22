using System.Globalization;
using System.Text;

namespace Lispish.Terminal;

/// <summary>
/// The outlines of printable ASCII in Roboto Regular (Apache License 2.0), drawn at any size by the rasteriser of SVG so that it
/// needs no font file and its text stays smooth when scaled. A character that is not ASCII is drawn as a question mark.
/// </summary>
internal static partial class VectorFont
{
    private const double UnitsPerEm = 2048;
    private const int CurveSteps = 8;

    private sealed record Glyph(double Advance, List<(char Op, double[] Args)> Path);

    private static readonly Lazy<Dictionary<char, Glyph>> Glyphs = new(Parse);

    private static Glyph Of(Rune r) =>
        r.IsBmp && Glyphs.Value.TryGetValue((char)r.Value, out var glyph) ? glyph : Glyphs.Value['?'];

    private static Dictionary<char, Glyph> Parse()
    {
        var glyphs = new Dictionary<char, Glyph>();
        foreach (var line in Data.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('#')) continue;
            // a code, an advance, then commands: a letter and its numbers
            var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var path = new List<(char, double[])>();
            for (var i = 2; i < tokens.Length;)
            {
                var op = tokens[i++][0];
                var count = op switch { 'M' or 'L' => 2, 'Q' => 4, 'C' => 6, _ => 0 };
                path.Add((op, tokens[i..(i + count)].Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray()));
                i += count;
            }

            glyphs[(char)int.Parse(tokens[0], CultureInfo.InvariantCulture)] = new Glyph(double.Parse(tokens[1], CultureInfo.InvariantCulture), path);
        }

        return glyphs;
    }

    /// <summary>How wide the text is at a font size, in the units of the size.</summary>
    public static double Width(string text, double size) => text.EnumerateRunes().Sum(r => Of(r).Advance) * size / UnitsPerEm;

    /// <summary>Adds the outlines of the text, its baseline starting at (x, y), to the contours as polygons.</summary>
    public static void Add(List<(double X, double Y)[]> contours, string text, double size, double x, double y)
    {
        var k = size / UnitsPerEm;
        foreach (var rune in text.EnumerateRunes())
        {
            var current = new List<(double, double)>();
            (double X, double Y) last = default;
            (double, double) At(double gx, double gy) => (x + gx * k, y - gy * k);
            void Close() { if (current.Count > 2) contours.Add([.. current]); current = []; }
            foreach (var (op, a) in Of(rune).Path)
            {
                switch (op)
                {
                    case 'M': Close(); last = (a[0], a[1]); current.Add(At(a[0], a[1])); break;
                    case 'L': last = (a[0], a[1]); current.Add(At(a[0], a[1])); break;
                    case 'Q':
                        for (var i = 1; i <= CurveSteps; i++)
                        {
                            var s = (double)i / CurveSteps;
                            var u = 1 - s;
                            current.Add(At(u * u * last.X + 2 * u * s * a[0] + s * s * a[2], u * u * last.Y + 2 * u * s * a[1] + s * s * a[3]));
                        }

                        last = (a[2], a[3]);
                        break;
                    case 'C':
                        for (var i = 1; i <= CurveSteps; i++)
                        {
                            var s = (double)i / CurveSteps;
                            var u = 1 - s;
                            current.Add(At(u * u * u * last.X + 3 * u * u * s * a[0] + 3 * u * s * s * a[2] + s * s * s * a[4],
                                u * u * u * last.Y + 3 * u * u * s * a[1] + 3 * u * s * s * a[3] + s * s * s * a[5]));
                        }

                        last = (a[4], a[5]);
                        break;
                    case 'Z': Close(); break;
                }
            }

            Close();
            x += Of(rune).Advance * k;
        }
    }
}
