using Lispish;

namespace Lispish.Tests;

/// <summary>
/// Guards the parser's allocation behavior. Measurements use the current thread's allocation counter, so they are
/// not disturbed by other tests running in parallel. Budgets leave headroom over today's numbers (see comments) so
/// they catch real regressions, such as reintroducing substrings, temporary lists or regexes, without being brittle.
/// </summary>
public class ParserAllocationTests
{
    private const int Iterations = 200;

    private static long Measure(string text, Func<string, object> parse)
    {
        // Warm up: JIT, static initialization and symbol interning must not count.
        for (var i = 0; i < 20; i++) parse(text);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Iterations; i++) parse(text);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static long MeasureParse(string text) => Measure(text, static t => Parser.Parse(t));

    [Theory]
    [InlineData("42")]          // small integers are cached
    [InlineData("-16")]
    [InlineData("255")]
    [InlineData("foo")]         // symbols are interned
    [InlineData("set!")]
    [InlineData("0xFF")]        // hex and radix integers share the small-integer cache
    [InlineData("2r1010")]
    [InlineData("0b")]          // all 256 bytes are cached
    [InlineData("200b")]
    [InlineData(@"#\a")]        // ASCII characters are cached
    [InlineData(@"#\space")]
    [InlineData(@"#\(")]
    [InlineData("nil")]         // constants are shared
    [InlineData("true")]
    [InlineData("false")]
    [InlineData(":keyword")]    // keywords are interned
    [InlineData("pkg:name")]    // so are package-qualified symbols
    [InlineData("pkg::name")]
    [InlineData("  #| block #| nested |# comment |# foo ")]
    [InlineData("()")]          // the empty list is shared
    [InlineData("  ; c\n (  ) ")]
    public void SharedValues_AllocateNothing(string text) =>
        Assert.Equal(0, MeasureParse(text));

    [Fact]
    public void Symbols_AreInterned() =>
        Assert.Same(Parser.Parse("some-symbol"), Parser.Parse("some-symbol"));

    [Fact]
    public void SmallIntegers_AreShared() =>
        Assert.Same(Parser.Parse("100"), Parser.Parse("100"));

    [Fact]
    public void LargeInteger_AllocatesOneNode()
    {
        // One IntValue (24 bytes); nothing for the token or the number parse.
        var perParse = MeasureParse("1000000") / Iterations;
        Assert.InRange(perParse, 1, 64);
    }

    [Fact]
    public void Double_AllocatesOneNode()
    {
        // One DoubleValue (24 bytes).
        var perParse = MeasureParse("12345.678") / Iterations;
        Assert.InRange(perParse, 1, 64);
    }

    [Fact]
    public void BigInt_AllocatesNoMoreThanItsValue()
    {
        // BigIntValue (24 bytes) + the BigInteger's digit array (~24 bytes); nothing for the token.
        var perParse = MeasureParse("123456789012345678901234567890N") / Iterations;
        Assert.InRange(perParse, 1, 160);
    }

    [Fact]
    public void Ratio_StaysWithinBudget()
    {
        // RatioValue (32 bytes), plus transient BigInteger work for the reduction.
        var perParse = MeasureParse("22/7") / Iterations;
        Assert.InRange(perParse, 1, 256);
    }

    [Fact]
    public void NonAsciiCharacter_AllocatesOneNode()
    {
        // One CharacterValue (24 bytes); includes a code point outside the BMP.
        var perParse = (MeasureParse(@"#\é") + MeasureParse(@"#\😀")) / (2 * Iterations);
        Assert.InRange(perParse, 1, 64);
    }

    [Fact]
    public void Decimal_AllocatesOneNode()
    {
        // One DecimalValue (32 bytes).
        var perParse = MeasureParse("12345.678M") / Iterations;
        Assert.InRange(perParse, 1, 64);
    }

    [Fact]
    public void StringWithoutEscapes_AllocatesStringAndNodeOnly()
    {
        // string "hello world" (~46 bytes) + StringValue (24 bytes).
        var perParse = MeasureParse("\"hello world\"") / Iterations;
        Assert.InRange(perParse, 1, 96);
    }

    [Fact]
    public void StringWithEscapes_AllocatesNoMoreThanWithout()
    {
        // Escapes must not need a StringBuilder or intermediate buffers.
        var perParse = MeasureParse("\"hello\\nworld\"") / Iterations;
        Assert.InRange(perParse, 1, 96);
    }

    [Fact]
    public void QuoteForm_AllocatesOnlyNodeAndArray()
    {
        // The quote head is a shared symbol, so a quoted symbol costs List (24 bytes) + 2-element array (40 bytes).
        var perParse = MeasureParse("'foo") / Iterations;
        Assert.InRange(perParse, 1, 96);
    }

    [Fact]
    public void StringWithUnicodeEscapes_AllocatesStringAndNodeOnly()
    {
        var perParse = MeasureParse("\"caf\\u00e9 \\u{1F600}\"") / Iterations;
        Assert.InRange(perParse, 1, 96);
    }

    [Fact]
    public void FlatList_AllocatesOnlyNodeAndArray()
    {
        // List (24 bytes) + array of 3 references (48 bytes); all elements here are shared or interned.
        var perParse = MeasureParse("(a b 1)") / Iterations;
        Assert.InRange(perParse, 1, 96);
    }

    [Fact]
    public void NestedLists_DoNotAllocateTemporaryCollections()
    {
        // 4 lists, each a node + exact-size array; no per-list List<T>/ToArray/ImmutableArray copies.
        // Roughly 4 * (24 + 32) = 224 bytes today.
        var perParse = MeasureParse("(a (b (c (d))))") / Iterations;
        Assert.InRange(perParse, 1, 320);
    }

    [Fact]
    public void RealisticProgram_StaysWithinBudget()
    {
        const string program = """
            (define (fib n) ; comment
              (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))
            (define greeting "hello world")
            (display (string-append greeting "!") 42 1.5 -7 foo bar baz)
            """;

        // ~1,130 bytes today (42 nodes, 12 lists); it was ~4,600 before the span-based rewrite.
        var perParse = Measure(program, static t => Parser.ParseAll(t)) / Iterations;
        Assert.InRange(perParse, 1, 1600);
    }

    [Fact]
    public void AllocationsGrowLinearlyWithInput()
    {
        // Doubling the input should roughly double allocations; a quadratic blow-up (for example from rebuilding
        // collections per element) would fail this.
        var small = string.Join(' ', Enumerable.Repeat("(f 1000 \"s\")", 100));
        var large = string.Join(' ', Enumerable.Repeat("(f 1000 \"s\")", 200));

        var smallBytes = Measure(small, static t => Parser.ParseAll(t));
        var largeBytes = Measure(large, static t => Parser.ParseAll(t));

        Assert.True(largeBytes < smallBytes * 2.5, $"small={smallBytes}, large={largeBytes}");
    }
}
