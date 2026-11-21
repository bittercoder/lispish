using Lispish;

namespace Lispish.Tests;

public class PositionTests
{
    private static SourcePosition P(int line, int column) => new(line, column);

    private static IEnumerable<SExprBase> Walk(SExprBase node)
    {
        yield return node;
        if (node is not List list) yield break;
        foreach (var child in list.Values)
            foreach (var descendant in Walk(child))
                yield return descendant;
    }

    private static List<SourcePosition> Positions(string text) =>
        Parser.ParseAll(text).Select(n => n.Position).ToList();

    [Fact]
    public void Positions_AreTrackedByDefault()
    {
        Assert.Equal(P(1, 1), Parser.Parse("x").Position);
    }

    [Theory]
    [InlineData("foo", 1, 1)]
    [InlineData("  foo", 1, 3)]
    [InlineData("\n\n  foo", 3, 3)]
    [InlineData("\tfoo", 1, 2)]
    [InlineData("; comment\nfoo", 2, 1)]
    [InlineData("; one\n; two\n   foo", 3, 4)]
    public void Atom_RecordsItsStart(string text, int line, int column) =>
        Assert.Equal(P(line, column), Parser.Parse(text).Position);

    [Fact]
    public void EveryKindOfAtom_RecordsPosition()
    {
        const string source = "42 foo :kw \"str\"\n  #\\a 1.5 nil true 1/2";
        var nodes = Parser.ParseAll(source);

        Assert.Equal(
            new[] { P(1, 1), P(1, 4), P(1, 8), P(1, 12), P(2, 3), P(2, 7), P(2, 11), P(2, 15), P(2, 20) },
            nodes.Select(n => n.Position));

        Assert.Equal(
            new[]
            {
                typeof(IntValue), typeof(Symbol), typeof(KeywordValue), typeof(StringValue), typeof(CharacterValue),
                typeof(DoubleValue), typeof(NilValue), typeof(BooleanValue), typeof(RatioValue)
            },
            nodes.Select(n => n.GetType()));
    }

    [Fact]
    public void NumberKinds_RecordPosition() =>
        Assert.Equal(
            new[] { P(1, 1), P(1, 5), P(1, 10), P(1, 31), P(1, 35), P(1, 40) },
            Positions("1/2 0xFF 99999999999999999999 1e3 2.5M 7b"));

    [Fact]
    public void Lists_StartAtTheirOpeningParenthesis()
    {
        var root = Parser.Parse("(a (b c)\n   (d))");
        var nodes = Walk(root).ToList();

        Assert.Equal(
            new[] { P(1, 1), P(1, 2), P(1, 4), P(1, 5), P(1, 7), P(2, 4), P(2, 5) },
            nodes.Select(n => n.Position));
    }

    [Fact]
    public void EmptyList_RecordsPosition() =>
        Assert.Equal(P(1, 3), Parser.Parse("  ()").Position);

    [Fact]
    public void QuoteForms_StartAtTheirPrefix_AndSoDoesTheSynthesizedHead()
    {
        var quote = (List)Parser.Parse("'x");
        Assert.Equal(P(1, 1), quote.Position);
        Assert.Equal(P(1, 1), quote.Values[0].Position); // the synthesized (quote ...) head
        Assert.Equal(P(1, 2), quote.Values[1].Position);

        var template = Parser.Parse("(a  `(b ,c ,@d))");
        Assert.Equal(
            new[]
            {
                P(1, 1),                    // (a ...)
                P(1, 2),                    // a
                P(1, 5), P(1, 5),           // `(...) and its quasiquote head
                P(1, 6),                    // (b ...)
                P(1, 7),                    // b
                P(1, 9), P(1, 9), P(1, 10), // ,c : list, head, c
                P(1, 12), P(1, 12), P(1, 14) // ,@d : list, head, d
            },
            Walk(template).Select(n => n.Position));
    }

    [Fact]
    public void BlockCommentsAndLineComments_DoNotThrowOffPositions() =>
        Assert.Equal(P(3, 9), Parser.Parse("; line comment\n#| block\nmore |# foo").Position);

    [Fact]
    public void Columns_CountUtf16CodeUnits()
    {
        // The emoji is a surrogate pair, so it occupies two columns.
        var list = (List)Parser.Parse("(\"😀\" x)");
        Assert.Equal(P(1, 7), list.Values[1].Position);
    }

    [Fact]
    public void MultiLineString_AdvancesTheLine()
    {
        var list = (List)Parser.Parse("(\"a\nb\" x)");
        Assert.Equal(P(1, 2), list.Values[0].Position);
        Assert.Equal(P(2, 4), list.Values[1].Position);
    }

    [Fact]
    public void WindowsLineEndings_CountAsOneLineBreak() =>
        Assert.Equal(new[] { P(1, 1), P(2, 1), P(3, 3) }, Positions("a\r\nb\r\n  c"));

    [Fact]
    public void RepeatedValues_AreSeparateNodesWithTheirOwnPositions()
    {
        var list = (List)Parser.Parse("(a a nil nil 1 1)");
        var values = list.Values;

        Assert.Equal(new[] { P(1, 2), P(1, 4), P(1, 6), P(1, 10), P(1, 14), P(1, 16) }, values.Select(v => v.Position));
        Assert.NotSame(values[0], values[1]);
        Assert.NotSame(values[2], values[3]);
        Assert.NotSame(values[4], values[5]);
        Assert.Equal(values[0], values[1]);
    }

    [Fact]
    public void EveryParsedNode_HasAKnownPosition()
    {
        const string program = """
            (define (fib n) ; comment
              (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))
            (define greeting "hello world" 'q `(a ,b ,@c) () nil true :k #\x 1/2 3N 4b 5f 6M 7.0)
            """;

        foreach (var node in Parser.ParseAll(program).SelectMany(Walk))
            Assert.True(node.Position.IsKnown, $"{node.ToSyntax()} has no position");
    }

    [Fact]
    public void Equality_IgnoresPositions()
    {
        var a = Parser.Parse("(a b)");
        var b = Parser.Parse("\n\n   (a   b)");

        Assert.NotEqual(a.Position, b.Position);
        Assert.Equal(a, b);
        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal<SExprBase>(new List(new Symbol("a"), new Symbol("b")), a);

        Assert.Equal(Parser.Parse("foo"), Parser.Parse("  foo"));
        Assert.Equal(Parser.Parse("1.5").GetHashCode(), Parser.Parse(" 1.5").GetHashCode());
        Assert.NotEqual(Parser.Parse("foo"), Parser.Parse("bar"));
    }

    [Fact]
    public void HandBuiltNodes_HaveUnknownPositions()
    {
        Assert.False(new Symbol("x").Position.IsKnown);
        Assert.False(new List(new IntValue(1)).Position.IsKnown);
        Assert.Equal(default, NilValue.Instance.Position);
        Assert.Equal("unknown", default(SourcePosition).ToString());
        Assert.Equal("3:9", P(3, 9).ToString());
    }

    [Fact]
    public void PositionCanBeSetOnACopy()
    {
        var located = new Symbol("x") with { Position = P(7, 8) };
        Assert.Equal(P(7, 8), located.Position);
        Assert.Equal(new Symbol("x"), located);
    }

    [Fact]
    public void ToSyntax_IsUnaffectedByPositions() =>
        Assert.Equal("(a 'b \"s\" 1.5 #\\a)", Parser.Parse("\n  (a   'b\n \"s\"  1.5 #\\a)").ToSyntax());

    [Fact]
    public void ParseErrors_StillReportLineAndColumn()
    {
        var ex = Assert.Throws<ParseException>(() => Parser.Parse("(a\n  (b\n"));
        Assert.Equal(2, ex.Line);
        Assert.Equal(3, ex.Column);
    }
}
