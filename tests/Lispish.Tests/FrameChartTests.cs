using System.Xml.Linq;
using Lispish;
using Lispish.Terminal;

namespace Lispish.Tests;

/// <summary>Charts of frames: the SVG that f/bar, f/line, f/scatter and f/histogram draw, and their plain text.</summary>
public class FrameChartTests
{
    private const string Require = "(require lispish.frames :as f)\n";
    private const string Sales = "(define sales (f/columns :fruit #(\"apple\" \"pear\" \"fig\") :units #(3 1 5)))\n";
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    private static Display Show(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.DisplayOf(evaluator.EvalAll(Require + Sales + source))!;
    }

    private static string SvgText(Display shown) => shown.Bundle.Single(e => e.Key == "image/svg+xml").Value;

    private static XElement Root(string source) => XDocument.Parse(SvgText(Show(source))).Root!;

    private static List<string> Texts(XElement root) => [.. root.Descendants(Svg + "text").Select(t => t.Value)];

    private static List<string> Tips(XElement root) => [.. root.Descendants(Svg + "title").Select(t => t.Value)];

    [Fact]
    public void ABarChartIsAPictureWithTheDataAsItsPlainText()
    {
        var shown = Show("(f/bar sales :x :fruit :y :units)");
        Assert.Equal(["text/plain", "image/svg+xml"], shown.Bundle.Select(e => e.Key));
        Assert.StartsWith("bar chart of units by fruit\n┌", shown.PlainText);
        Assert.EndsWith("3 rows, 2 columns", shown.PlainText);
        var root = XDocument.Parse(SvgText(shown)).Root!;
        Assert.Equal("bar chart of units by fruit", (string?)root.Attribute("aria-label"));
        Assert.Equal(["fruit: apple\nunits: 3", "fruit: pear\nunits: 1", "fruit: fig\nunits: 5"], Tips(root));
        foreach (var text in new[] { "apple", "pear", "fig", "fruit", "units", "3", "1", "5" }) Assert.Contains(text, Texts(root));
    }

    [Theory]
    [InlineData("(f/bar sales :x :fruit :y :units :title \"Sales\")")]
    [InlineData("(f/bar (f/columns :n #(\"a\" \"b\" \"a\" \"b\") :s #(1 1 2 2) :v #(1 -2 3 4)) :x :n :y :v :series :s)")]
    [InlineData("(f/line (f/columns :x #(1 2 3 4) :y #(1.5 nil 3.0 2.0)) :x :x :y :y)")]
    [InlineData("(f/line (f/columns :d (list (new System.DateOnly 2026 1 1) (new System.DateOnly 2026 3 1)) :y #(1 2)) :x :d :y :y :theme :dark)")]
    [InlineData("(f/scatter (f/columns :x (range 0 16) :k (map (lambda (i) (rem i 8)) (range 0 16))) :x :x :y :x :series :k)")]
    [InlineData("(f/histogram sales :units)")]
    [InlineData("(f/bar (f/head sales 0) :x :fruit :y :units)")]
    public void TheTerminalsOwnRasteriserDrawsEveryChart(string source)
    {
        var shown = Show(source);
        Assert.NotNull(new SvgRasterizer().Rasterize("image/svg+xml", SvgText(shown)));
    }

    [Fact]
    public void AChartFollowsThePageUnlessAThemeIsGiven()
    {
        var follows = Root("(f/bar sales :x :fruit :y :units)");
        Assert.Contains("#ffffff:#191919", (string)follows.Attribute("data-lispish-dark")!);
        var dark = Root("(f/bar sales :x :fruit :y :units :theme :dark)");
        Assert.Null(dark.Attribute("data-lispish-dark"));
        Assert.Equal("#191919", (string?)dark.Descendants(Svg + "rect").First().Attribute("fill"));
    }

    [Fact]
    public void SeriesGetAColourEachInOrderAndALegend()
    {
        var root = Root("""
            (f/line (f/columns :day #(1 2 1 2) :who #("ann" "ann" "bob" "bob") :n #(1 2 3 4))
                    :x :day :y :n :series :who)
            """);
        Assert.Equal(["#257de0", "#f47230"],
            root.Descendants(Svg + "path").Select(p => (string)p.Attribute("stroke")!));
        // once in the legend, and once at the end of the line
        Assert.Equal(2, Texts(root).Count(t => t == "ann"));
    }

    [Fact]
    public void ALineRunsInOrderOfXAndBreaksWhereAValueIsMissing()
    {
        var root = Root("(f/line (f/columns :x #(5 1 2 3 4) :y #(9 1 2 nil 4)) :x :x :y :y)");
        var paths = root.Descendants(Svg + "path").Select(p => (string)p.Attribute("d")!).ToList();
        Assert.Equal(2, paths.Count);
        Assert.Equal(["x: 1\ny: 1", "x: 2\ny: 2", "x: 4\ny: 4", "x: 5\ny: 9"], Tips(root));
    }

    [Fact]
    public void NumbersThatNoAxisReachesAreLeftOut()
    {
        const string frame = "(define odd (f/columns :x #(1 2 3 4) :y (list 1.0 (/ 0.0 0.0) 1e308 -1e308)))\n";
        Assert.Single(Tips(Root(frame + "(f/bar odd :x :x :y :y)")));
        Assert.Equal(["y: 1 to 2\ncount: 1"], Tips(Root("(f/histogram (f/columns :y (list 1.5 1e308)) :y)")));
    }

    [Fact]
    public void DatesAreReadAlongTheAxisByMonth()
    {
        var root = Root("""
            (f/line (f/columns :day (list (new System.DateOnly 2026 1 1) (new System.DateOnly 2026 4 30)) :n #(1 2))
                    :x :day :y :n)
            """);
        foreach (var month in new[] { "Jan 2026", "Feb 2026", "Mar 2026", "Apr 2026" }) Assert.Contains(month, Texts(root));
    }

    [Fact]
    public void AHistogramCountsValuesIntoBins()
    {
        var shown = Show("(f/histogram (f/columns :v #(0 1 2 3 4 10 nil)) :v :bins 2)");
        Assert.Equal(["v: 0 to 5\ncount: 5", "v: 5 to 10\ncount: 1"], Tips(XDocument.Parse(SvgText(shown)).Root!));
        Assert.Contains("│    0.0 │    5.0 │     5 │", shown.PlainText);
    }

    [Fact]
    public void LongNamesPutBarsOnTheirSides()
    {
        var root = Root("""
            (f/bar (f/columns :product #("Stainless steel water bottle" "Ceramic pour-over coffee dripper"
                                         "Bamboo cutting board" "Linen apron" "Canvas tote bag") :n #(5 4 3 2 1))
                   :x :product :y :n)
            """);
        Assert.Contains("Ceramic pour-over coffee dripper", Texts(root));
    }

    [Fact]
    public void TextIsEscaped()
    {
        var root = Root("(f/bar (f/columns :k #(\"<a & \\\"b\\\">\") :n #(1)) :x :k :y :n)");
        Assert.Contains("<a & \"b\">", Texts(root));
    }

    [Fact]
    public void ALazyPlanIsRunForItsChart() =>
        Assert.Equal(2, Tips(Root("(f/bar (f/where (f/lazy sales) (> :units 2)) :x :fruit :y :units)")).Count);

    [Fact]
    public void AChartWithAnIdTakesThePlaceOfTheOneBefore()
    {
        var shown = Show("(update-display \"sales\" (f/bar sales :x :fruit :y :units))");
        Assert.Equal("sales", shown.UpdateId);
        Assert.Contains(shown.Bundle, e => e.Key == "image/svg+xml");
    }
}
