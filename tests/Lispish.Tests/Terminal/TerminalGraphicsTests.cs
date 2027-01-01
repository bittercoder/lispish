using System.Text;
using Lispish.Terminal;

namespace Lispish.Tests.Terminal;

public class TerminalGraphicsTests
{
    private const string Esc = "\u001b";

    // The blank line above a picture, and the move of the cursor that is its margin at the left.
    private const string Margin = "\n\u001b[2C";

    // A 2x1 PNG header is enough to size an image: signature, then IHDR with width and height.
    private static byte[] Png(int width, int height)
    {
        var bytes = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 }.CopyTo(bytes, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(16), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(20), height);
        return bytes;
    }

    private static Dictionary<string, string> Env(params (string, string)[] pairs) =>
        pairs.ToDictionary(p => p.Item1, p => p.Item2);

    private sealed class FakeRasterizer(string media, byte[]? png) : IImageRasterizer
    {
        public int Calls;
        public bool CanRasterize(string mediaType) => mediaType == media;
        public byte[]? Rasterize(string mediaType, string data, RasterSize? size = null) { Calls++; return png; }
    }

    private static Display Bundle(params (string, string)[] entries) =>
        new(entries.Select(e => KeyValuePair.Create(e.Item1, e.Item2)).ToList(), null);

    // --- KittyGraphics

    [Fact]
    public void ASmallImageIsOneChunkThatIsTransmittedAndDisplayed()
    {
        var data = new byte[] { 1, 2, 3 };
        Assert.Equal($"{Esc}_Ga=T,f=100,q=2,m=0;AQID{Esc}\\", KittyGraphics.Transmit(data));
    }

    [Fact]
    public void ALargeImageIsSentInChunksOf4096CharactersWithContinuationFlags()
    {
        var data = new byte[6000]; // 8000 base64 characters
        var text = KittyGraphics.Transmit(data);
        var chunks = text.Split(Esc + "\\", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, chunks.Length);
        Assert.StartsWith($"{Esc}_Ga=T,f=100,q=2,m=1;", chunks[0]);
        Assert.Equal(4096, chunks[0].Length - chunks[0].IndexOf(';') - 1);
        Assert.StartsWith($"{Esc}_Gm=0;", chunks[1]);
        Assert.Equal(8000 - 4096, chunks[1].Length - chunks[1].IndexOf(';') - 1);
    }

    [Fact]
    public void ColumnsRowsAndAnIdAreKeysOfTheFirstChunk() =>
        Assert.Equal($"{Esc}_Ga=T,f=100,q=2,i=7,c=40,r=10,m=0;AQID{Esc}\\", KittyGraphics.Transmit([1, 2, 3], columns: 40, rows: 10, id: 7));

    [Fact]
    public void ImagesAreDeletedByIdOrAll()
    {
        Assert.Equal($"{Esc}_Ga=d,d=I,i=7,q=2{Esc}\\", KittyGraphics.Delete(7));
        Assert.Equal($"{Esc}_Ga=d,d=A,q=2{Esc}\\", KittyGraphics.DeleteAll());
    }

    [Fact]
    public void ThePixelSizeIsReadFromThePngHeader()
    {
        Assert.Equal((300, 200), KittyGraphics.PixelSize(Png(300, 200)));
        Assert.Null(KittyGraphics.PixelSize([1, 2, 3]));
    }

    // --- Detection

    [Theory]
    [InlineData("TERM_PROGRAM", "ghostty")]
    [InlineData("TERM_PROGRAM", "WezTerm")]
    [InlineData("KITTY_WINDOW_ID", "3")]
    [InlineData("TERM", "xterm-kitty")]
    [InlineData("TERM", "xterm-ghostty")]
    [InlineData("REX_SERVER", "x")]
    [InlineData("REX_BLOCK", "1")]
    public void TerminalsThatDrawKittyGraphicsAreRecognisedByTheEnvironment(string name, string value) =>
        Assert.True(TerminalGraphics.Detect(Env((name, value)), outputRedirected: false));

    [Fact]
    public void OtherTerminalsAreNotDetected() =>
        Assert.False(TerminalGraphics.Detect(Env(("TERM", "xterm-256color"), ("TERM_PROGRAM", "Apple_Terminal")), false));

    [Fact]
    public void RedirectedOutputNeverGetsGraphicsEvenWhenForced()
    {
        Assert.False(TerminalGraphics.Detect(Env(("TERM", "xterm-kitty")), outputRedirected: true));
        Assert.False(TerminalGraphics.Detect(Env(("LISPISH_GRAPHICS", "kitty")), outputRedirected: true));
    }

    [Fact]
    public void TmuxAndScreenDisableDetectionButNotForcing()
    {
        Assert.False(TerminalGraphics.Detect(Env(("TERM", "xterm-kitty"), ("TMUX", "/tmp/x")), false));
        Assert.False(TerminalGraphics.Detect(Env(("KITTY_WINDOW_ID", "1"), ("STY", "1")), false));
        Assert.True(TerminalGraphics.Detect(Env(("LISPISH_GRAPHICS", "kitty"), ("TMUX", "/tmp/x")), false));
    }

    [Fact]
    public void TheEnvironmentSwitchForcesOrDisables()
    {
        Assert.True(TerminalGraphics.Detect(Env(("LISPISH_GRAPHICS", "kitty")), false));
        Assert.False(TerminalGraphics.Detect(Env(("LISPISH_GRAPHICS", "off"), ("TERM", "xterm-kitty")), false));
        Assert.True(TerminalGraphics.Detect(Env(("LISPISH_GRAPHICS", "auto"), ("TERM", "xterm-kitty")), false));
    }

    // --- Showing

    private static (TerminalGraphics Graphics, StringWriter Output) Make(bool enabled, params IImageRasterizer[] rasterizers)
    {
        var output = new StringWriter { NewLine = "\n" };
        return (new TerminalGraphics(output, enabled, () => 80, rasterizers), output);
    }

    [Fact]
    public void AnImageIsDrawnAndFollowedByANewline()
    {
        var (graphics, output) = Make(true);
        var png = Png(300, 200);
        graphics.Show(Bundle(("text/plain", "pic"), ("image/png", Convert.ToBase64String(png))));
        Assert.Equal(Margin + KittyGraphics.Transmit(png, columns: 15) + "\n", output.ToString());
    }

    [Fact]
    public void WithGraphicsOffOnlyThePlainTextIsWritten()
    {
        var (graphics, output) = Make(false);
        graphics.Show(Bundle(("text/plain", "pic"), ("image/png", Convert.ToBase64String(Png(1, 1)))));
        Assert.Equal("pic\n", output.ToString());
    }

    [Fact]
    public void AMediaTypeIsDrawnThroughARasterizerAndCachedByContent()
    {
        var rasterizer = new FakeRasterizer("text/vnd.mermaid", Png(100, 50));
        var (graphics, output) = Make(true, rasterizer);
        var display = Bundle(("text/plain", "graph"), ("text/vnd.mermaid", "graph TD; A-->B"));
        graphics.Show(display);
        graphics.Show(display);
        Assert.Equal(1, rasterizer.Calls);
        Assert.Contains($"{Esc}_Ga=T", output.ToString());
        Assert.DoesNotContain("graph\n", output.ToString());
    }

    [Fact]
    public void WithoutARasterizerThePlainTextIsShownWithAHintOnce()
    {
        var (graphics, output) = Make(true);
        var display = Bundle(("text/plain", "graph"), ("text/vnd.mermaid", "graph TD; A-->B"));
        graphics.Show(display);
        graphics.Show(display);
        var text = output.ToString();
        Assert.DoesNotContain("_Ga=", text);
        Assert.Equal(2, text.Split("graph\n").Length - 1);
        Assert.Equal(1, text.Split("mmdc").Length - 1);
    }

    private static string HintOn(string platform)
    {
        var output = new StringWriter { NewLine = "\n" };
        new TerminalGraphics(output, true, () => 80, [], platform: platform)
            .Show(Bundle(("text/plain", "graph"), ("text/vnd.mermaid", "graph TD; A-->B")));
        return output.ToString();
    }

    [Fact]
    public void TheHintOnMacOSGivesTheCommandsOfHomebrewAndNpm()
    {
        var text = HintOn("macos");
        Assert.Contains("brew install librsvg", text);
        Assert.Contains("npm install -g @mermaid-js/mermaid-cli", text);
        Assert.DoesNotContain("scoop", text);
    }

    [Fact]
    public void TheHintOnWindowsGivesTheCommandsOfScoopWingetAndNpm()
    {
        var text = HintOn("windows");
        Assert.Contains("scoop install resvg", text);
        Assert.Contains("winget install linebender.resvg", text);
        Assert.Contains("npm install -g @mermaid-js/mermaid-cli", text);
        Assert.DoesNotContain("brew", text);
    }

    [Fact]
    public void TheHintOnAnotherSystemNamesTheToolsAndNoPackageManager()
    {
        var text = HintOn("other");
        Assert.Contains("rsvg-convert", text);
        Assert.Contains("mmdc", text);
        Assert.DoesNotContain("brew", text);
        Assert.DoesNotContain("scoop", text);
    }

    [Fact]
    public void ForcingKittyNeverDrawsToRedirectedOutput()
    {
        var output = new StringWriter { NewLine = "\n" };
        var graphics = new TerminalGraphics(output, true, () => 80, [], outputRedirected: true) { Mode = "kitty" };
        Assert.False(graphics.Enabled);
    }

    [Fact]
    public void AFailedRasterizationIsTriedAgainNextTime()
    {
        var rasterizer = new FakeRasterizer("text/vnd.mermaid", null);
        var (graphics, _) = Make(true, rasterizer);
        var display = Bundle(("text/plain", "g"), ("text/vnd.mermaid", "x"));
        graphics.Show(display);
        graphics.Show(display);
        Assert.Equal(2, rasterizer.Calls);
    }

    [Fact]
    public void NoHintIsGivenForAFormNoToolCouldDraw()
    {
        var (graphics, output) = Make(true);
        graphics.Show(Bundle(("text/plain", "h"), ("text/html", "<b/>")));
        Assert.Equal("h\n", output.ToString());
    }

    [Fact]
    public void AFailedRasterizerFallsBackToText()
    {
        var (graphics, output) = Make(true, new FakeRasterizer("image/svg+xml", null));
        graphics.Show(Bundle(("text/plain", "svg"), ("image/svg+xml", "<svg/>")));
        Assert.StartsWith("svg\n", output.ToString());
        Assert.DoesNotContain("_Ga=", output.ToString());
    }

    [Fact]
    public void ADisplayWithAnIdDeletesWhatItReplaces()
    {
        var (graphics, output) = Make(true);
        var png = Convert.ToBase64String(Png(10, 10));
        var display = new Display([KeyValuePair.Create("text/plain", "p"), KeyValuePair.Create("image/png", png)], "u1");
        graphics.Show(display);
        graphics.Show(display);
        Assert.Equal(1, output.ToString().Split($"{Esc}_Ga=d,d=I,i=1,q=2").Length - 1);
    }

    [Fact]
    public void TheModeCanBeChangedAtRuntime()
    {
        var (graphics, output) = Make(false);
        graphics.Mode = "kitty";
        Assert.True(graphics.Enabled);
        graphics.Mode = "off";
        Assert.False(graphics.Enabled);
        Assert.Throws<ArgumentException>(() => graphics.Mode = "sixel");
    }

    // --- Command rasterizers

    private static string FakeTool(string name, string body)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, name);
        if (OperatingSystem.IsWindows()) File.WriteAllText(path, "#!/bin/sh\n" + body);
        else WriteInAnotherProcess(path, "#!/bin/sh\n" + body);
        return dir;
    }

    // A process that another test starts while this one has the script open for writing holds it open too, and Linux
    // will not run a file that is open for writing. So the script is written by a process that starts no other.
    private static void WriteInAnotherProcess(string path, string text)
    {
        var start = new System.Diagnostics.ProcessStartInfo("/bin/sh") { RedirectStandardInput = true };
        foreach (var argument in new[] { "-c", "cat > \"$0\" && chmod 700 \"$0\"", path })
            start.ArgumentList.Add(argument);
        using var shell = System.Diagnostics.Process.Start(start)!;
        shell.StandardInput.Write(text);
        shell.StandardInput.Close();
        shell.WaitForExit();
        Assert.Equal(0, shell.ExitCode);
    }

    [Fact]
    public void MermaidIsRenderedByMmdcWithArgumentsPassedAsAnArray()
    {
        if (OperatingSystem.IsWindows()) return;
        // Writes the argument after -o, and records the input, so injection through the text would show.
        var dir = FakeTool("mmdc", "while [ $# -gt 0 ]; do case $1 in -i) in=$2; shift;; -o) out=$2; shift;; esac; shift; done\ncp \"$in\" \"$out\"\n");
        var rasterizer = new CommandRasterizer("text/vnd.mermaid", "mmdc", ["-i", "{in}", "-o", "{out}"], ".mmd", dir);
        var text = "graph TD; A-->B; $(touch /tmp/pwned)";
        Assert.Equal(Encoding.UTF8.GetBytes(text), rasterizer.Rasterize("text/vnd.mermaid", text));
    }

    [Fact]
    public void ABinaryPictureIsGivenToTheToolAsTheBytesItIsInBase64()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = FakeTool("conv", "cp \"$1\" \"$2\"\n");
        var rasterizer = new CommandRasterizer("image/jpeg", "conv", ["{in}", "{out}"], ".jpg", dir, base64Input: true);
        var bytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 1, 2 };
        Assert.Equal(bytes, rasterizer.Rasterize("image/jpeg", Convert.ToBase64String(bytes)));
        Assert.Null(rasterizer.Rasterize("image/jpeg", "not base64!"));
    }

    [Fact]
    public void APictureOfAnotherFormatIsDrawnThroughARasterizerAndNotTheText()
    {
        var png = Png(40, 20);
        var (graphics, output) = Make(true, new FakeRasterizer("image/jpeg", png));
        graphics.Show(Bundle(("text/plain", "[image/jpeg]"), ("image/jpeg", Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0]))));
        Assert.StartsWith(Margin + "\u001b_G", output.ToString());
        Assert.DoesNotContain("[image/jpeg]", output.ToString());
    }

    [Fact]
    public void APictureThatAToolFailedToConvertIsNotToldToInstallATool()
    {
        var (graphics, output) = Make(true, new FakeRasterizer("image/jpeg", null));
        graphics.Show(Bundle(("text/plain", "[image/jpeg, 4 bytes]"), ("image/jpeg", Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0]))));
        Assert.Equal("[image/jpeg, 4 bytes]\n", output.ToString());
    }

    [Fact]
    public void APictureNothingCanConvertShowsItsTextWithAHintOnce()
    {
        var (graphics, output) = Make(true);
        var jpeg = Bundle(("text/plain", "[image/jpeg, 4 bytes]"), ("image/jpeg", Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0])));
        graphics.Show(jpeg);
        graphics.Show(jpeg);
        var text = output.ToString();
        Assert.Equal(2, text.Split("[image/jpeg, 4 bytes]").Length - 1);
        Assert.Equal(1, text.Split("ImageMagick").Length - 1);
    }

    [Fact]
    public void ARasterizerWithNoToolOnThePathCannotRasterize()
    {
        var rasterizer = new CommandRasterizer("text/vnd.mermaid", "mmdc-not-here", ["{in}", "{out}"], ".mmd", Path.GetTempPath());
        Assert.False(rasterizer.CanRasterize("text/vnd.mermaid"));
        Assert.Null(rasterizer.Rasterize("text/vnd.mermaid", "x"));
    }

    [Fact]
    public void AToolThatFailsOrIsTooSlowGivesNull()
    {
        if (OperatingSystem.IsWindows()) return;
        var failing = FakeTool("bad", "exit 1\n");
        Assert.Null(new CommandRasterizer("image/svg+xml", "bad", ["{in}", "{out}"], ".svg", failing).Rasterize("image/svg+xml", "<svg/>"));
        var slow = FakeTool("slow", "sleep 20\n");
        Assert.Null(new CommandRasterizer("image/svg+xml", "slow", ["{in}", "{out}"], ".svg", slow, TimeSpan.FromMilliseconds(300))
            .Rasterize("image/svg+xml", "<svg/>"));
    }
}

public class ReplGraphicsTests
{
    private sealed class Mermaid : IImageRasterizer
    {
        public bool CanRasterize(string mediaType) => mediaType == "text/vnd.mermaid";
        public byte[]? Rasterize(string mediaType, string data, RasterSize? size = null) => [1, 2, 3];
    }

    private static string Run(string input, bool enabled)
    {
        var output = new StringWriter { NewLine = "\n" };
        var graphics = new TerminalGraphics(output, enabled, () => 80, [new Mermaid()]);
        Repl.Run(new StringReader(input), output, graphics: graphics);
        return output.ToString();
    }

    [Fact]
    public void ADiagramIsDrawnWhenGraphicsAreOn() =>
        Assert.Contains("\u001b_Ga=T,f=100,q=2,m=0;AQID\u001b\\\n", Run("(show-mermaid \"graph TD; A-->B\")\n", true));

    [Fact]
    public void NothingIsDrawnWhenGraphicsAreOff() =>
        Assert.DoesNotContain("_Ga=", Run("(show-mermaid \"graph TD; A-->B\")\n", false));

    [Fact]
    public void TheGraphicsCommandChangesTheModeAndReportsIt()
    {
        var text = Run("(graphics)\n(graphics off)\n(show-mermaid \"a\")\n(graphics kitty)\n(show-mermaid \"b\")\n(graphics sixel)\n", true);
        Assert.Contains("graphics: auto", text);
        Assert.Contains("a\n", text);
        Assert.Single(text.Split("_Ga=T").Skip(1));
        Assert.Contains("graphics mode must be auto, kitty or off", text);
    }
}
