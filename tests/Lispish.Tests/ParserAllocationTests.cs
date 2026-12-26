using Lispish;

namespace Lispish.Tests;

/// <summary>
/// Guards the parser's allocation behavior. Every occurrence is its own node (so it can carry a position); what must
/// not be duplicated is text: tokens are never copied into temporary strings, and symbol/keyword names are interned.
/// Measurements use the current thread's allocation counter, so parallel tests don't disturb them. Budgets leave
/// headroom over today's numbers so they catch real regressions (substrings, temporary lists, regexes) without
/// being brittle.
/// </summary>
public class ParserAllocationTests
{
    private const int Iterations = 200;

    private static long Measure(string text, Func<string, object> parse)
    {
        // Warm up: JIT, static initialization and name interning must not count.
        for (var i = 0; i < 20; i++) parse(text);

        // The least of several measurements: in a busy process one can count more than the parser allocated, and what
        // the parser does allocate is in every one.
        var least = long.MaxValue;
        for (var round = 0; round < 5; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < Iterations; i++) parse(text);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }

    private static long PerParse(string text) => Measure(text, static t => Parser.Parse(t)) / Iterations;

    [Theory]
    [InlineData("foo")]
    [InlineData("set!")]
    [InlineData("pkg:name")]
    [InlineData("pkg::name")]
    [InlineData(":keyword")]
    [InlineData("nil")]
    [InlineData("true")]
    [InlineData("42")]
    [InlineData("1000000")]
    [InlineData("0xFF")]
    [InlineData("2r1010")]
    [InlineData("200b")]
    [InlineData("12345.678")]
    [InlineData("12345.678M")]
    [InlineData(@"#\a")]
    [InlineData(@"#\space")]
    [InlineData(@"#\😀")]
    [InlineData("()")]
    [InlineData("  #| block #| nested |# comment |# foo ")]
    public void Atom_AllocatesOnlyItsOwnNode(string text)
    {
        // One node of at most ~48 bytes; nothing for the token, the number parse, or an already-seen name.
        Assert.InRange(PerParse(text), 1, 64);
    }

    [Fact]
    public void Symbol_NamesAreInterned()
    {
        var a = (Symbol)Parser.Parse("some-symbol");
        var b = (Symbol)Parser.Parse("some-symbol");
        Assert.NotSame(a, b);               // each occurrence is its own node
        Assert.Same(a.Name, b.Name);        // but the name is stored once
    }

    [Fact]
    public void Symbol_NamesAreInternedAcrossInputs()
    {
        var a = (Symbol)Parser.Parse("zzz-name");
        var list = (List)Parser.Parse("(zzz-name zzz-name)");
        Assert.Same(a.Name, ((Symbol)list[0]).Name);
        Assert.Same(a.Name, ((Symbol)list[1]).Name);
    }

    [Fact]
    public void QualifiedSymbol_PartsAreInterned()
    {
        var list = (List)Parser.Parse("(pkg:a pkg::b)");
        Assert.Same(((Symbol)list[0]).Package, ((Symbol)list[1]).Package);
    }

    [Fact]
    public void Keyword_NamesAreInterned()
    {
        var list = (List)Parser.Parse("(:key :key)");
        Assert.Same(((KeywordValue)list[0]).Name, ((KeywordValue)list[1]).Name);
    }

    [Fact]
    public void QuoteHead_NameIsInterned()
    {
        var list = (List)Parser.Parse("('a (quote b))");
        Assert.Same(((Symbol)((List)list[0])[0]).Name, ((Symbol)((List)list[1])[0]).Name);
    }

    [Fact]
    public void BigInt_AllocatesNoMoreThanItsValue()
    {
        // BigIntValue + the BigInteger's digit array; nothing for the token.
        Assert.InRange(PerParse("123456789012345678901234567890N"), 1, 200);
    }

    [Fact]
    public void Ratio_StaysWithinBudget() => Assert.InRange(PerParse("22/7"), 1, 320);

    [Fact]
    public void StringWithoutEscapes_AllocatesStringAndNodeOnly() =>
        Assert.InRange(PerParse("\"hello world\""), 1, 96); // string (~46 bytes) + StringValue

    [Fact]
    public void StringWithEscapes_AllocatesNoMoreThanWithout() =>
        Assert.InRange(PerParse("\"hello\\nworld\""), 1, 96); // no StringBuilder or intermediate buffers

    [Fact]
    public void StringWithUnicodeEscapes_AllocatesStringAndNodeOnly() =>
        Assert.InRange(PerParse("\"caf\\u00e9 \\u{1F600}\""), 1, 96);

    [Fact]
    public void QuoteForm_AllocatesOnlyNodesAndArray() =>
        Assert.InRange(PerParse("'foo"), 1, 208); // 2 list cells + quote Symbol + foo Symbol (each 8 bytes more for its cache)

    [Fact]
    public void FlatList_AllocatesOnlyNodesAndCells() =>
        Assert.InRange(PerParse("(a b 1)"), 1, 320); // 3 nodes + a ~48 byte list cell for each

    [Fact]
    public void NestedLists_DoNotAllocateTemporaryCollections() =>
        Assert.InRange(PerParse("(a (b (c (d))))"), 1, 600); // 4 symbols + 7 list cells, nothing else

    [Fact]
    public void RealisticProgram_StaysWithinBudget()
    {
        const string program = """
            (define (fib n) ; comment
              (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))
            (define greeting "hello world")
            (display (string-append greeting "!") 42 1.5 -7 foo bar baz)
            """;

        // Nodes, one list cell per item and one string literal; it was ~4,600 before the span-based rewrite.
        var perParse = Measure(program, static t => Parser.ParseAll(t)) / Iterations;
        Assert.InRange(perParse, 1, 3600); // each Symbol holds a reference to the global binding it found
    }

    [Fact]
    public void AllocationsGrowLinearlyWithInput()
    {
        // Doubling the input should roughly double allocations; a quadratic blow-up would fail this.
        var small = string.Join(' ', Enumerable.Repeat("(f 1000 \"s\" x)", 100));
        var large = string.Join(' ', Enumerable.Repeat("(f 1000 \"s\" x)", 200));

        var smallBytes = Measure(small, static t => Parser.ParseAll(t));
        var largeBytes = Measure(large, static t => Parser.ParseAll(t));

        Assert.True(largeBytes < smallBytes * 2.5, $"small={smallBytes}, large={largeBytes}");
    }
}
