using Lispish.Terminal;

namespace Lispish.Tests.Terminal;

/// <summary>Diagrams in the terminal are drawn at the pixels the terminal has: its cell size, no scaling by the terminal, real text.</summary>
public class SharpTerminalTests
{
    private const string Esc = "\u001b";

    // The blank line above a picture, and the move of the cursor that is its margin at the left.
    private const string Margin = "\n\u001b[2C";

    private static byte[] Png(int width, int height)
    {
        var bytes = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 }.CopyTo(bytes, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        return bytes;
    }

    private sealed class Recording(string media) : IImageRasterizer
    {
        public RasterSize? Size;
        public bool CanRasterize(string mediaType) => mediaType == media;
        public byte[]? Rasterize(string mediaType, string data, RasterSize? size = null)
        {
            Size = size;
            return Png(size?.Width ?? 100, 50);
        }
    }

    private static string Svg(int width) => $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {width} 100\" width=\"{width}\" height=\"100\"/>";

    private static (TerminalGraphics Graphics, StringWriter Output) Make(IImageRasterizer rasterizer, int columns = 80, int cellWidth = 16)
    {
        var output = new StringWriter { NewLine = "\n" };
        return (new TerminalGraphics(output, true, () => columns, [rasterizer], cell: () => new CellSize(cellWidth, cellWidth * 2)), output);
    }

    private static Display Bundle(params (string, string)[] entries) =>
        new(entries.Select(e => KeyValuePair.Create(e.Item1, e.Item2)).ToList(), null);

    // ---- cell size

    [Fact]
    public void TheCellSizeComesFromThePixelSizeOfTheWindow() =>
        Assert.Equal(new CellSize(20, 40), TerminalCells.Detect(() => new WindowSize(100, 50, 2000, 2000), _ => null));

    [Fact]
    public void WhenTheWindowHasNoPixelsTheCellSizeIsAskedOfTheTerminal()
    {
        var asked = new List<string>();
        var size = TerminalCells.Detect(() => new WindowSize(100, 50, 0, 0), q => { asked.Add(q); return q == $"{Esc}[16t" ? $"{Esc}[6;36;18t" : null; });
        Assert.Equal(new CellSize(18, 36), size);
        Assert.Equal([$"{Esc}[16t"], asked);
    }

    [Fact]
    public void FailingThatTheTextAreaInPixelsIsDividedByTheCells()
    {
        var size = TerminalCells.Detect(() => new WindowSize(100, 50, 0, 0), q => q == $"{Esc}[14t" ? $"{Esc}[4;1800;1600t" : null);
        Assert.Equal(new CellSize(16, 36), size);
    }

    [Fact]
    public void WithNothingToGoOnTheCellsAreThoseOfATwiceDensityScreen()
    {
        Assert.Equal(TerminalCells.Default, TerminalCells.Detect(() => null, _ => null));
        Assert.Equal(TerminalCells.Default, TerminalCells.Detect(() => new WindowSize(0, 0, 0, 0), _ => "garbage"));
        Assert.Equal((20, 40), (TerminalCells.Default.Width, TerminalCells.Default.Height));
        Assert.True(TerminalCells.Default.Guessed);
        Assert.False(new CellSize(20, 40).Guessed);
    }

    // ---- sizes

    [Fact]
    public void AnSvgIsDrawnAtTheColumnsItNeedsTimesTheCellWidthAndTheTerminalDoesNotScaleIt()
    {
        var rasterizer = new Recording("image/svg+xml");
        var (graphics, output) = Make(rasterizer);
        graphics.Show(Bundle(("text/plain", "p"), ("image/svg+xml", Svg(500)))); // 10 pixels a column: 50 columns
        Assert.Equal(50 * 16, rasterizer.Size?.Width);
        Assert.Equal(1.6, rasterizer.Size?.Scale);
        Assert.Equal(Margin + KittyGraphics.Transmit(Png(800, 50)) + "\n", output.ToString());
        Assert.DoesNotContain(",c=", output.ToString());
    }

    [Fact]
    public void AnSvgWiderThanTheTerminalIsDrawnSmallerByTheRasterizerNotTheTerminal()
    {
        var rasterizer = new Recording("image/svg+xml");
        var (graphics, output) = Make(rasterizer, columns: 60);
        graphics.Show(Bundle(("image/svg+xml", Svg(5000))));
        Assert.Equal(58 * 16, rasterizer.Size?.Width); // 60 columns, less the margin
        Assert.DoesNotContain(",c=", output.ToString());
    }

    [Fact]
    public void APngThatIsWiderThanTheTerminalIsScaledByTheTerminalToItsColumns()
    {
        var (graphics, output) = Make(new Recording("none"), columns: 60);
        var png = Png(3000, 100);
        graphics.Show(Bundle(("image/png", Convert.ToBase64String(png))));
        Assert.Equal(Margin + KittyGraphics.Transmit(png, columns: 58) + "\n", output.ToString());
    }

    [Fact]
    public void APngThatFitsIsShownAtItsNaturalSize()
    {
        var (graphics, output) = Make(new Recording("none"));
        var png = Png(300, 100);
        graphics.Show(Bundle(("image/png", Convert.ToBase64String(png))));
        Assert.Equal(Margin + KittyGraphics.Transmit(png) + "\n", output.ToString());
    }

    [Fact]
    public void ATextRasterizerIsToldTheScaleOfTheCells()
    {
        var rasterizer = new Recording("text/vnd.mermaid");
        var (graphics, _) = Make(rasterizer, cellWidth: 20);
        graphics.Show(Bundle(("text/vnd.mermaid", "graph TD; A-->B")));
        Assert.Equal(2.0, rasterizer.Size?.Scale);
    }

    // ---- tools

    private static string FakeTool(string name, string script)
    {
        var dir = Directory.CreateTempSubdirectory("lispish-fake").FullName;
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, "#!/bin/sh\n" + script);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return dir;
    }

    [Fact]
    public void AToolOnThePathDrawsSvgBeforeTheNativeRasterizer()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = FakeTool("rsvg-convert", "exit 0\n");
        Assert.IsType<CommandRasterizer>(TerminalGraphics.Rasterizers(dir).First(r => r.CanRasterize("image/svg+xml")));
        Assert.IsType<SvgRasterizer>(TerminalGraphics.Rasterizers("/nowhere").First(r => r.CanRasterize("image/svg+xml")));
    }

    [Fact]
    public void ThePixelWidthIsPassedToTheTool()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = FakeTool("rsvg-convert", "while [ $# -gt 0 ]; do case $1 in -o) out=$2; shift;; esac; args=\"$args $1\"; shift; done\necho \"$args\" > \"$out\"\n");
        var tool = CommandRasterizer.Svg(dir)[0];
        var text = System.Text.Encoding.UTF8.GetString(tool.Rasterize("image/svg+xml", "<svg/>", new RasterSize(800, 1.6))!);
        Assert.Contains("-w 800", text);
    }

    // ---- text

    private const string Page = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 120 40\"><rect width=\"120\" height=\"40\" fill=\"#fff\"/>"
        + "<text x=\"10\" y=\"28\" font-size=\"24\" fill=\"#000\">Sharp</text></svg>";

    [Fact]
    public void TheSizeAskedForIsTheSizeDrawn()
    {
        var image = SvgRasterizerTests.Decode(new SvgRasterizer().Rasterize("image/svg+xml", Page, new RasterSize(480, 4))!);
        Assert.Equal((480, 160), (image.Width, image.Height));
    }

    [Fact]
    public void TextIsAntiAliasedWithManyLevelsOfGreyAlongItsEdges()
    {
        var image = SvgRasterizerTests.Decode(new SvgRasterizer().Rasterize("image/svg+xml", Page, new RasterSize(480, 4))!);
        var levels = new HashSet<byte>();
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++) levels.Add(image.At(x, y).R);
        Assert.True(levels.Count > 16, $"{levels.Count} levels");
        Assert.True(image.AnyDark(0, 0, image.Width, image.Height));
    }

    [Fact]
    public void ProportionalTextIsMeasuredByItsGlyphs()
    {
        Assert.True(VectorFont.Width("iiiiii", 20) < VectorFont.Width("WWWWWW", 20));
        Assert.InRange(VectorFont.Width("H", 20), 8, 18);
    }

    [Fact]
    public void TextAnchoredInTheMiddleIsCentredOnItsPoint()
    {
        var image = SvgRasterizerTests.Decode(new SvgRasterizer().Rasterize("image/svg+xml",
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 30\"><rect width=\"100\" height=\"30\" fill=\"#fff\"/><text x=\"50\" y=\"22\" font-size=\"20\" text-anchor=\"middle\" fill=\"#000\">HI</text></svg>", new RasterSize(400, 4))!);
        int left = int.MaxValue, right = -1;
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
                if (image.At(x, y).R < 128) { left = Math.Min(left, x); right = Math.Max(right, x); }
        Assert.InRange((left + right) / 2.0, 190, 210);
    }

    // ---- review

    [Fact]
    public void ATerminalThatReportsNoColumnsStillDrawsAtLeastOneColumn()
    {
        var (graphics, output) = Make(new Recording("image/svg+xml"), columns: 0);
        graphics.Show(Bundle(("image/svg+xml", Svg(500))));
        Assert.Contains("_Ga=T", output.ToString());
    }

    [Fact]
    public void WhenTheCellSizeIsGuessedTheTerminalIsToldTheColumnsSoThatAnyDensityFits()
    {
        var rasterizer = new Recording("image/svg+xml");
        var output = new StringWriter { NewLine = "\n" };
        var graphics = new TerminalGraphics(output, true, () => 80, [rasterizer], cell: () => TerminalCells.Default);
        graphics.Show(Bundle(("image/svg+xml", Svg(500))));
        Assert.Equal(Margin + KittyGraphics.Transmit(Png(1000, 50), columns: 50) + "\n", output.ToString());
    }

    [Fact]
    public void TheWidthOfAnSvgIsReadAfterAnXmlDeclarationWithEitherKindOfQuote()
    {
        var rasterizer = new Recording("image/svg+xml");
        var (graphics, _) = Make(rasterizer);
        graphics.Show(Bundle(("image/svg+xml", "<?xml version=\"1.0\"?>\n<!-- c -->\n<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 200 100'/>")));
        Assert.Equal(20 * 16, rasterizer.Size?.Width);
    }

    [Theory]
    [InlineData(1280, 1000)]
    [InlineData(1700, 847)]
    [InlineData(800, 333)]
    public void TheWidthDrawnIsExactlyTheWidthAskedFor(int width, int viewWidth)
    {
        var svg = $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {viewWidth} 77\"><rect width=\"3\" height=\"3\"/></svg>";
        var image = SvgRasterizerTests.Decode(new SvgRasterizer().Rasterize("image/svg+xml", svg, new RasterSize(width, 1))!);
        Assert.Equal(width, image.Width);
    }

    [Fact]
    public void ACharacterBeyondTheBasicPlaneIsOneGlyph() =>
        Assert.Equal(VectorFont.Width("?", 20), VectorFont.Width("\U0001F600", 20));

    [Fact]
    public void TheWidthOfAnSvgInPointsIsNotTakenForPixelsAndOneWithNoSizeFillsTheTerminal()
    {
        var rasterizer = new Recording("image/svg+xml");
        var (graphics, _) = Make(rasterizer);
        graphics.Show(Bundle(("image/svg+xml", "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"120\" height=\"50\" data-x=\"a>b\"/>")));
        Assert.Equal(12 * 16, rasterizer.Size?.Width);
        graphics.Show(Bundle(("image/svg+xml", "<svg xmlns=\"http://www.w3.org/2000/svg\"><g/></svg>")));
        Assert.Equal(78 * 16, rasterizer.Size?.Width); // 80 columns, less the margin
    }
}
