using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Lispish.Terminal;

namespace Lispish.Tests.Terminal;

/// <summary>The rasteriser of SVG that draws flow pictures without a tool: a valid PNG of the right size, with the picture in it.</summary>
public class SvgRasterizerTests
{
    private sealed record Image(int Width, int Height, byte[] Rgba)
    {
        public (byte R, byte G, byte B, byte A) At(int x, int y)
        {
            var i = (y * Width + x) * 4;
            return (Rgba[i], Rgba[i + 1], Rgba[i + 2], Rgba[i + 3]);
        }

        public bool AnyDark(int x0, int y0, int x1, int y1)
        {
            for (var y = y0; y < y1; y++)
                for (var x = x0; x < x1; x++)
                    if (At(x, y) is var (r, g, b, _) && r + g + b < 300) return true;
            return false;
        }
    }

    /// <summary>Reads a PNG as the format says, checking the signature, each chunk's checksum, and the end.</summary>
    private static Image Decode(byte[] png)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        var position = 8;
        int width = 0, height = 0;
        var idat = new MemoryStream();
        var ended = false;
        while (position < png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position));
            var type = Encoding.ASCII.GetString(png, position + 4, 4);
            var body = png.AsSpan(position + 4, 4 + length);
            Assert.Equal(BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(position + 8 + length)), PngEncoder.Crc32(body));
            if (type == "IHDR")
            {
                (width, height) = (BinaryPrimitives.ReadInt32BigEndian(body[4..]), BinaryPrimitives.ReadInt32BigEndian(body[8..]));
                Assert.Equal(new byte[] { 8, 6, 0, 0, 0 }, body[12..17].ToArray());
            }
            else if (type == "IDAT") idat.Write(body[4..]);
            else if (type == "IEND") ended = true;
            position += 12 + length;
        }

        Assert.True(ended);
        idat.Position = 0;
        using var inflated = new MemoryStream();
        using (var z = new ZLibStream(idat, CompressionMode.Decompress)) z.CopyTo(inflated);
        var raw = inflated.ToArray();
        Assert.Equal(height * (1 + width * 4), raw.Length);
        var rgba = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            Assert.Equal(0, raw[y * (1 + width * 4)]);
            Buffer.BlockCopy(raw, y * (1 + width * 4) + 1, rgba, y * width * 4, width * 4);
        }

        return new Image(width, height, rgba);
    }

    private static Image Draw(string svg, double scale = 1) =>
        Decode(new SvgRasterizer(scale).Rasterize("image/svg+xml", svg) ?? throw new Exception("not drawn"));

    private const string Open = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 40 20\">";

    [Fact]
    public void ItDrawsSvgOnly()
    {
        var rasterizer = new SvgRasterizer();
        Assert.True(rasterizer.CanRasterize("image/svg+xml"));
        Assert.False(rasterizer.CanRasterize("text/vnd.mermaid"));
        Assert.Null(rasterizer.Rasterize("text/vnd.mermaid", "graph TD; A-->B"));
    }

    [Fact]
    public void ThePngIsTheViewBoxTimesTheScale()
    {
        var image = Draw(Open + "</svg>", scale: 2);
        Assert.Equal((80, 40), (image.Width, image.Height));
    }

    [Fact]
    public void AFilledRectCoversItsPixelsAndLeavesTheRestClear()
    {
        var image = Draw(Open + "<rect x=\"10\" y=\"5\" width=\"10\" height=\"10\" fill=\"#ff0000\"/></svg>");
        Assert.Equal((255, 0, 0, 255), image.At(15, 10));
        Assert.Equal((byte)0, image.At(5, 10).A);
        Assert.Equal((byte)0, image.At(25, 10).A);
    }

    [Fact]
    public void EdgesAreAntiAliased()
    {
        var image = Draw(Open + "<rect x=\"10.5\" y=\"5\" width=\"10\" height=\"10\" fill=\"#000000\"/></svg>");
        var edge = image.At(10, 10).A;
        Assert.InRange(edge, 100, 155); // half covered
    }

    [Fact]
    public void ACircleAndAPolygonAreFilled()
    {
        var image = Draw(Open + "<circle cx=\"10\" cy=\"10\" r=\"8\" fill=\"#00ff00\"/><polygon points=\"30,2 38,18 22,18\" fill=\"#0000ff\"/></svg>");
        Assert.Equal((0, 255, 0, 255), image.At(10, 10));
        Assert.Equal((byte)0, image.At(1, 1).A); // outside the circle
        Assert.Equal((0, 0, 255, 255), image.At(30, 14));
    }

    [Fact]
    public void ACubicCurveIsStroked()
    {
        var image = Draw(Open + "<path d=\"M 2 10 C 14 10 26 10 38 10\" fill=\"none\" stroke=\"#000\" stroke-width=\"2\"/></svg>");
        Assert.True(image.At(20, 10).A > 200);
        Assert.Equal((byte)0, image.At(20, 3).A);
    }

    [Fact]
    public void AStrokeIsDrawnAroundAFilledShape()
    {
        var image = Draw(Open + "<rect x=\"10\" y=\"5\" width=\"20\" height=\"10\" rx=\"3\" fill=\"#ffffff\" stroke=\"#000000\" stroke-width=\"2\"/></svg>");
        Assert.True(image.At(20, 5) is { R: < 40, A: 255 }); // on the border
        Assert.Equal((255, 255, 255, 255), image.At(20, 10));
    }

    [Fact]
    public void TextIsDrawnInTheBitmapFontAndAnchoredInTheMiddle()
    {
        var image = Draw("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 30\"><rect width=\"100\" height=\"30\" fill=\"#fff\"/>"
            + "<text x=\"50\" y=\"20\" text-anchor=\"middle\" font-size=\"20\" fill=\"#000\">HI</text></svg>");
        Assert.True(image.AnyDark(38, 6, 62, 21)); // around the middle
        Assert.False(image.AnyDark(0, 0, 30, 30)); // and only there
        Assert.False(image.AnyDark(70, 0, 100, 30));
    }

    [Fact]
    public void WhatItCannotDrawIsLeftToATool()
    {
        var rasterizer = new SvgRasterizer();
        Assert.Null(rasterizer.Rasterize("image/svg+xml", Open + "<style>rect{fill:red}</style></svg>"));
        Assert.Null(rasterizer.Rasterize("image/svg+xml", Open + "<g transform=\"scale(2)\"/></svg>"));
        Assert.Null(rasterizer.Rasterize("image/svg+xml", Open + "<image href=\"x.png\"/></svg>"));
        Assert.Null(rasterizer.Rasterize("image/svg+xml", Open + "<rect width=\"1\" height=\"1\" fill=\"url(#g)\"/></svg>"));
        Assert.Null(rasterizer.Rasterize("image/svg+xml", "<svg"));
        Assert.Null(rasterizer.Rasterize("image/svg+xml", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>")); // no size
    }

    [Fact]
    public void AHostileDocumentGivesNullAndDoesNotThrow()
    {
        var rasterizer = new SvgRasterizer();
        var deep = Open + string.Concat(Enumerable.Repeat("<g>", 20000)) + string.Concat(Enumerable.Repeat("</g>", 20000)) + "</svg>";
        Assert.Null(rasterizer.Rasterize("image/svg+xml", deep));
        var bomb = "<!DOCTYPE svg [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\">]>" + Open + "<text x=\"1\" y=\"9\">&b;</text></svg>";
        Assert.Null(rasterizer.Rasterize("image/svg+xml", bomb));
    }

    [Fact]
    public void TheRootIsCheckedForWhatItCannotDrawToo()
    {
        var rasterizer = new SvgRasterizer();
        Assert.Null(rasterizer.Rasterize("image/svg+xml", "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 4 4\" style=\"background:#000\"/>"));
        Assert.Null(rasterizer.Rasterize("image/svg+xml", "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 4 4\" transform=\"scale(2)\"/>"));
    }

    [Fact]
    public void ABigPictureIsDrawnSmallerAndAHugeOneNotAtAll()
    {
        var big = new SvgRasterizer(2).Rasterize("image/svg+xml", "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 4000 1900\"/>");
        var image = Decode(big!);
        Assert.True((long)image.Width * image.Height <= 4_000_000);
        Assert.True(image.Width < 8000 && image.Width >= 2000);
        Assert.Null(new SvgRasterizer(2).Rasterize("image/svg+xml", "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100000 100000\"/>"));
    }

    [Fact]
    public void ACurveStrokedAtNormalSizeHasNoGapsAtItsCorners()
    {
        // a thin stroke of a rounded outline, at scale 1: every pixel along the top edge is covered
        var image = Draw(Open + "<rect x=\"5\" y=\"5\" width=\"30\" height=\"10\" rx=\"4\" fill=\"none\" stroke=\"#000\" stroke-width=\"1.5\"/></svg>");
        for (var x = 11; x < 29; x++) Assert.True(image.At(x, 5).A > 150 || image.At(x, 4).A > 150, $"x={x}");
        for (var y = 8; y < 12; y++) Assert.True(image.At(5, y).A > 150 || image.At(4, y).A > 150, $"y={y}");
    }

    // ---- a flow picture

    private static string FlowSvg(string name) => FlowSvgTests.Eval($"(flow/->svg {name})");

    [Fact]
    public void AFlowPictureIsAValidPngWithItsNodesDrawn()
    {
        var svg = FlowSvg("triage");
        var root = System.Xml.Linq.XDocument.Parse(svg).Root!;
        var box = ((string)root.Attribute("viewBox")!).Split(' ').Select(int.Parse).ToArray();
        var image = Draw(svg, scale: 2);
        Assert.Equal((box[2] * 2, box[3] * 2), (image.Width, image.Height));
        Assert.Equal((255, 255, 255, 255), image.At(2, 2)); // the background

        var ns = (System.Xml.Linq.XNamespace)"http://www.w3.org/2000/svg";
        var nodes = root.Elements(ns + "g").Where(g => ((string?)g.Attribute("class") ?? "").StartsWith("node ")).ToList();
        Assert.Equal(6, nodes.Count);
        foreach (var node in nodes)
        {
            var text = node.Elements(ns + "text").First();
            var (x, y) = (int.Parse((string)text.Attribute("x")!) * 2, int.Parse((string)text.Attribute("y")!) * 2);
            Assert.True(image.AnyDark(x - 12, y - 16, x + 12, y + 2), $"text of {(string)node.Element(ns + "title")!} is drawn");
        }
    }

    [Fact]
    public void TheDarkThemeHasADarkBackground()
    {
        var image = Draw(FlowSvgTests.Eval("(flow/->svg linear :theme :dark)"));
        Assert.Equal((13, 17, 23, 255), image.At(1, 1));
    }

    [Fact]
    public void TheSameDocumentGivesTheSameBytes()
    {
        var svg = FlowSvg("running");
        Assert.Equal(new SvgRasterizer().Rasterize("image/svg+xml", svg), new SvgRasterizer().Rasterize("image/svg+xml", svg));
    }

    [Fact]
    public void EveryGlyphOfTheFontIsFiveWideAndAtMostNineHigh()
    {
        for (var c = ' '; c <= '~'; c++)
        {
            var rows = BitmapFont.Rows(c);
            Assert.True(rows.Length <= 9, $"{c}");
            Assert.All(rows, row => Assert.Equal(5, row.Length));
            if (c != ' ') Assert.Contains(rows, row => row.Contains('#'));
        }
    }

    // ---- in the terminal

    [Fact]
    public void ForTheTerminalTheNativeRasterizerComesBeforeTheTools()
    {
        var all = TerminalGraphics.Rasterizers("/nowhere");
        Assert.IsType<SvgRasterizer>(all[0]);
        Assert.All(all.Skip(1), r => Assert.IsType<CommandRasterizer>(r));
    }

    [Fact]
    public void TheReplDrawsAFlowAsAnImageWithoutAnyTool()
    {
        var output = new StringWriter { NewLine = "\n" };
        var graphics = new TerminalGraphics(output, true, () => 120, TerminalGraphics.Rasterizers("/nowhere"));
        Repl.Run(new StringReader(FlowRenderTests.Prelude + "\nlinear\nrunning\n"), output, graphics: graphics);
        var text = output.ToString();
        Assert.Equal(2, text.Split("\u001b_Ga=T,f=100,q=2").Length - 1);
        Assert.DoesNotContain("orders-queue (source)", text);
    }

    [Fact]
    public void AnSvgNothingCanDrawIsShownAsTextWithAHint()
    {
        var output = new StringWriter { NewLine = "\n" };
        var graphics = new TerminalGraphics(output, true, () => 120, TerminalGraphics.Rasterizers("/nowhere"));
        graphics.Show(new Display([KeyValuePair.Create("text/plain", "plain"), KeyValuePair.Create("image/svg+xml", "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 4 4\"><style>a{}</style></svg>")], null));
        Assert.StartsWith("plain\n; Install", output.ToString());
        Assert.Contains("rsvg-convert", output.ToString());
    }

    [Fact]
    public void WhenGraphicsAreOffTheReplShowsTheAscii()
    {
        var output = new StringWriter { NewLine = "\n" };
        var graphics = new TerminalGraphics(output, false, () => 120, TerminalGraphics.Rasterizers("/nowhere"));
        Repl.Run(new StringReader(FlowRenderTests.Prelude + "\nlinear\n"), output, graphics: graphics);
        Assert.Contains("orders-queue (source) --> parse-order", output.ToString());
    }
}
