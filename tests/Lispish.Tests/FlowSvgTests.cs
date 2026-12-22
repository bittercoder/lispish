using System.Text.RegularExpressions;
using System.Xml.Linq;
using Lispish;

namespace Lispish.Tests;

/// <summary>flow/->svg: a layered picture of a flow graph, a pure function of the data.</summary>
public class FlowSvgTests
{
    internal static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(FlowRenderTests.Prelude + "\n" + source)) result = evaluator.Eval(expression);
        return result is StringValue s ? s.Value : result.ToSyntax();
    }

    private static XElement Svg(string source) => XDocument.Parse(Eval(source)).Root!;

    private static readonly XNamespace Ns = "http://www.w3.org/2000/svg";

    private static IEnumerable<XElement> Nodes(XElement svg) =>
        svg.Elements(Ns + "g").Where(g => ((string?)g.Attribute("class") ?? "").StartsWith("node "));

    private static (int X, int Y, int W, int H) Bounds(XElement g)
    {
        var shape = g.Elements().First(e => e.Name.LocalName is "rect" or "circle" or "polygon");
        if (shape.Name.LocalName == "circle")
        {
            var (cx, cy, r) = (int.Parse((string)shape.Attribute("cx")!), int.Parse((string)shape.Attribute("cy")!), int.Parse((string)shape.Attribute("r")!));
            return (cx - r, cy - r, 2 * r, 2 * r);
        }

        if (shape.Name.LocalName == "polygon")
        {
            var pts = ((string)shape.Attribute("points")!).Split(' ').Select(p => p.Split(',').Select(int.Parse).ToArray()).ToArray();
            var (x0, y0) = (pts.Min(p => p[0]), pts.Min(p => p[1]));
            return (x0, y0, pts.Max(p => p[0]) - x0, pts.Max(p => p[1]) - y0);
        }

        return (int.Parse((string)shape.Attribute("x")!), int.Parse((string)shape.Attribute("y")!),
            int.Parse((string)shape.Attribute("width")!), int.Parse((string)shape.Attribute("height")!));
    }

    // The pictures are kept in Fixtures/flow-svg, and the text of each is the whole of the specification of its layout. To change
    // what is drawn, change them, and look at them with any viewer.
    [Theory]
    [InlineData("(flow/->svg linear)", "linear.svg")]
    [InlineData("(flow/->svg running)", "running.svg")]
    [InlineData("(flow/->svg outer)", "outer.svg")]
    [InlineData("(flow/->svg triage :theme :dark)", "triage-dark.svg")]
    public void ThePictureIsAsKeptInTheFixture(string source, string file) =>
        Assert.Equal(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "flow-svg", file)).TrimEnd('\n'), Eval(source));

    [Fact]
    public void ANodeHoverSaysWhatItDoesWhenItHasADocstring()
    {
        var svg = Svg("""
            (define documented
              (-> (flow/graph 'd)
                  (flow/append-node 'src (flow/node (flow/source (list 1)) '() {:id 'src :doc "Where the numbers come from."}))
                  (flow/append-node 'out (flow/node (flow/sink fn1) '(src) {:id 'out}))))
            (flow/->svg documented)
            """);
        var titles = Nodes(svg).Select(g => g.Element(Ns + "title")!.Value).ToList();
        Assert.Equal(["src: Where the numbers come from.", "out"], titles);
    }

    [Fact]
    public void TheDocumentIsStandaloneWithAViewBoxAndNoScript()
    {
        var text = Eval("(flow/->svg linear)");
        var svg = XDocument.Parse(text).Root!;
        Assert.Equal(Ns + "svg", svg.Name);
        Assert.Matches(@"^0 0 \d+ \d+$", (string)svg.Attribute("viewBox")!);
        Assert.DoesNotContain("<script", text);
        Assert.DoesNotContain("<style", text);
        Assert.DoesNotContain("var(", text);
    }

    [Fact]
    public void AGraphHasANodePerNodeAndAnEdgePerEdge()
    {
        var svg = Svg("(flow/->svg triage)");
        Assert.Equal(6, Nodes(svg).Count());
        Assert.Equal(6, svg.Elements(Ns + "path").Count(p => (string?)p.Attribute("class") == "edge"));
    }

    [Fact]
    public void TheSameGraphGivesTheSameText() =>
        Assert.Equal(Eval("(flow/->svg triage)"), Eval("(flow/->svg triage)"));

    [Fact]
    public void ALaterLayerIsFurtherRightThanThoseThatFeedIt()
    {
        var svg = Svg("(flow/->svg triage)");
        var left = Nodes(svg).ToDictionary(g => (string)g.Element(Ns + "title")!, Bounds);
        foreach (var (from, to) in new[] { ("tickets", "route"), ("route", "enrich"), ("enrich", "all"), ("all", "store") })
            Assert.True(left[from].X + left[from].W < left[to].X, $"{from} is left of {to}");
    }

    [Theory]
    [InlineData("linear")]
    [InlineData("triage")]
    [InlineData("outer")]
    [InlineData("running")]
    public void NoNodeOverlapsAnother(string name)
    {
        var boxes = Nodes(Svg($"(flow/->svg {name})")).Select(Bounds).ToList();
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
            {
                var (a, b) = (boxes[i], boxes[j]);
                var apart = a.X + a.W <= b.X || b.X + b.W <= a.X || a.Y + a.H <= b.Y || b.Y + b.H <= a.Y;
                Assert.True(apart, $"{i} and {j} overlap");
            }
    }

    [Fact]
    public void EachKindHasItsShape()
    {
        var svg = Svg("(flow/->svg triage)");
        string Shape(string id) => Nodes(svg).First(g => (string)g.Element(Ns + "title")! == id).Elements().First(e => e.Name.LocalName is "rect" or "circle" or "polygon").Name.LocalName;
        Assert.Equal("rect", Shape("tickets"));
        Assert.Equal("polygon", Shape("route"));
        Assert.Equal("circle", Shape("all"));
        Assert.Contains("rx=\"24\"", Eval("(flow/->svg triage)")); // the stadium of the source
    }

    [Fact]
    public void ParallelismIsABadgeAndTheEdgeLabelsAreDrawn()
    {
        var text = Eval("(flow/->svg triage)");
        Assert.Contains(">x4</text>", text);
        Assert.Contains(">normal</text>", text);
        Assert.Contains(">slide 10</text>", text);
    }

    [Fact]
    public void ASnapshotColoursNodesByStateAndDrawsQueueDepth()
    {
        var text = Eval("(flow/->svg running)");
        Assert.Contains("class=\"node stage running\"", text);
        Assert.Contains("class=\"node stage blocked\"", text);
        Assert.Contains("class=\"node stage done\"", text);
        Assert.Contains("fill=\"#cfe8ff\"", text);
        Assert.Contains("fill=\"#ffe9b3\"", text);
        Assert.Matches(new Regex("<rect x=\"\\d+\" y=\"\\d+\" width=\"40\" height=\"5\""), text); // the track of a bar
    }

    [Fact]
    public void ASubflowIsAClusterAroundItsNodes()
    {
        var svg = Svg("(flow/->svg outer)");
        var cluster = svg.Elements(Ns + "g").First(g => (string?)g.Attribute("class") == "cluster");
        var (cx, cy, cw, ch) = Bounds(cluster);
        var box = ((string)svg.Attribute("viewBox")!).Split(' ').Select(int.Parse).ToArray();
        Assert.True(cx >= 0 && cy >= 0 && cx + cw <= box[2] && cy + ch <= box[3], "the cluster is inside the picture");
        foreach (var node in Nodes(svg).Where(n => ((string)n.Element(Ns + "title")!).StartsWith("enrich/")))
        {
            var (x, y, w, h) = Bounds(node);
            Assert.True(x >= cx && y >= cy && x + w <= cx + cw && y + h <= cy + ch);
        }

        Assert.Contains(">enrich</text>", Eval("(flow/->svg outer)"));
    }

    [Fact]
    public void TheDarkThemeChangesTheColours()
    {
        Assert.Contains("fill=\"#0d1117\"", Eval("(flow/->svg linear :theme :dark)"));
        Assert.Contains("fill=\"#ffffff\"", Eval("(flow/->svg linear)"));
        Assert.ThrowsAny<Exception>(() => Eval("(flow/->svg linear :theme :neon)"));
    }

    [Fact]
    public void ACycleStillDrawsEveryEdge()
    {
        var svg = Svg("""
            (flow/->svg (-> (flow/graph 'loop)
                            (add 'a (flow/map fn1) 'b)
                            (add 'b (flow/map fn1) 'a)))
            """);
        Assert.Equal(2, Nodes(svg).Count());
        Assert.Equal(2, svg.Elements(Ns + "path").Count(p => (string?)p.Attribute("class") == "edge"));
    }

    [Fact]
    public void TextIsEscaped()
    {
        var text = Eval("""
            (flow/->svg (-> (flow/graph 'e) (add 'a (flow/source fn1) ) ) )
            """);
        XDocument.Parse(text);
        var odd = Eval("""
            (flow/->svg (-> (flow/graph 'e) (add 'a<b> (flow/source fn1))))
            """);
        Assert.Contains("a&lt;b&gt;", odd);
        XDocument.Parse(odd);
    }

    [Fact]
    public void AnEmptyGraphIsAnEmptyPicture() =>
        Assert.Equal("svg", Svg("(flow/->svg (flow/graph 'nothing))").Name.LocalName);
}
