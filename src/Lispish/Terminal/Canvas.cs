namespace Lispish.Terminal;

/// <summary>A picture of premultiplied RGBA floats, drawn on by filling polygons with anti-aliasing: four sub-scanlines a pixel, and exact coverage along each.</summary>
internal sealed class Canvas(int width, int height)
{
    private const int Sub = 4;
    private readonly float[] _pixels = new float[width * height * 4];

    public int Width => width;
    public int Height => height;

    /// <summary>Fills the area the contours enclose by the non-zero rule with a colour (r, g, b, a in 0..1, not premultiplied).</summary>
    public void Fill(List<(double X, double Y)[]> contours, (float R, float G, float B, float A) colour)
    {
        if (colour.A <= 0 || contours.Count == 0) return;
        double top = double.MaxValue, bottom = double.MinValue;
        foreach (var contour in contours)
            foreach (var (_, y) in contour) { top = Math.Min(top, y); bottom = Math.Max(bottom, y); }

        var first = Math.Max(0, (int)Math.Floor(top));
        var last = Math.Min(height - 1, (int)Math.Ceiling(bottom));
        var coverage = new float[width];
        var crossings = new List<(double X, int Direction)>();
        for (var py = first; py <= last; py++)
        {
            Array.Clear(coverage);
            var any = false;
            for (var k = 0; k < Sub; k++)
            {
                var y = py + (k + 0.5) / Sub;
                crossings.Clear();
                foreach (var contour in contours)
                    for (var i = 0; i < contour.Length; i++)
                    {
                        var (x0, y0) = contour[i];
                        var (x1, y1) = contour[(i + 1) % contour.Length];
                        if (y0 == y1 || y < Math.Min(y0, y1) || y >= Math.Max(y0, y1)) continue;
                        crossings.Add((x0 + (y - y0) / (y1 - y0) * (x1 - x0), y1 > y0 ? 1 : -1));
                    }

                crossings.Sort((a, b) => a.X.CompareTo(b.X));
                var winding = 0;
                for (var i = 0; i + 1 < crossings.Count; i++)
                {
                    winding += crossings[i].Direction;
                    if (winding == 0) continue;
                    Span(coverage, crossings[i].X, crossings[i + 1].X);
                    any = true;
                }
            }

            if (any) Blend(py, coverage, colour);
        }
    }

    private void Span(float[] coverage, double from, double to)
    {
        from = Math.Max(0, from);
        to = Math.Min(width, to);
        if (to <= from) return;
        var a = (int)Math.Floor(from);
        var b = Math.Min(width - 1, (int)Math.Floor(to));
        const float Weight = 1f / Sub;
        if (a == b) { coverage[a] += (float)(to - from) * Weight; return; }
        coverage[a] += (float)(a + 1 - from) * Weight;
        for (var x = a + 1; x < b; x++) coverage[x] += Weight;
        coverage[b] += (float)(to - b) * Weight;
    }

    private void Blend(int py, float[] coverage, (float R, float G, float B, float A) c)
    {
        for (var x = 0; x < width; x++)
        {
            var a = Math.Min(1f, coverage[x]) * c.A;
            if (a <= 0) continue;
            var i = (py * width + x) * 4;
            var keep = 1 - a;
            _pixels[i] = _pixels[i] * keep + c.R * a;
            _pixels[i + 1] = _pixels[i + 1] * keep + c.G * a;
            _pixels[i + 2] = _pixels[i + 2] * keep + c.B * a;
            _pixels[i + 3] = _pixels[i + 3] * keep + a;
        }
    }

    /// <summary>The 8-bit RGBA bytes, not premultiplied.</summary>
    public byte[] ToRgba()
    {
        var bytes = new byte[_pixels.Length];
        for (var i = 0; i < _pixels.Length; i += 4)
        {
            var a = _pixels[i + 3];
            for (var k = 0; k < 3; k++) bytes[i + k] = a <= 0 ? (byte)0 : (byte)Math.Clamp((int)Math.Round(_pixels[i + k] / a * 255), 0, 255);
            bytes[i + 3] = (byte)Math.Clamp((int)Math.Round(a * 255), 0, 255);
        }

        return bytes;
    }
}
