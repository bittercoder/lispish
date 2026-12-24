using Lispish;

namespace Lispish.Tests;

/// <summary>
/// The loops that work several values at once give what one value at a time gives, at every length up to a few vectors
/// and beyond, so that each tail is tried. The expected values here are worked out by the plainest loop there is. Run
/// with DOTNET_EnableHWIntrinsic=0 too, which takes the path for a machine without SIMD.
/// </summary>
public class FrameAccelerationTests
{
    private static readonly int[] Lengths = [.. Enumerable.Range(0, 70), 127, 128, 129, 1000, 4099];

    private static readonly long[] Longs =
        [0, 1, -1, 7, -13, 9007199254740992, 9007199254740993, -9007199254740993, long.MaxValue, long.MinValue, 1L << 62];

    private static readonly double[] Doubles =
        [0.0, -0.0, 0.5, -0.5, 1, 9007199254740992.0, 1e300, -1e300, double.NaN, double.PositiveInfinity,
            double.NegativeInfinity, double.Epsilon];

    private static T[] Pick<T>(Random random, T[] from, int length) =>
        [.. Enumerable.Range(0, length).Select(_ => from[random.Next(from.Length)])];

    private static bool[]? Mask(Random random, int length, int kind) => kind switch
    {
        0 => null,
        // A mask that marks nothing, as a slice of a column can have.
        1 => new bool[length],
        2 => [.. Enumerable.Range(0, length).Select(_ => random.Next(5) == 0)],
        _ => [.. Enumerable.Repeat(true, length)]
    };

    private static FrameColumn.TypedColumn<T> Typed<T>(FrameColumn column) => (FrameColumn.TypedColumn<T>)column;

    private static bool Is(bool[]? mask, int i) => mask is not null && mask[i];

    private static long Bits(double value) => double.IsNaN(value) ? -1 : BitConverter.DoubleToInt64Bits(value);

    private static void AssertMissing<T>(FrameColumn made, bool[]? a, bool[]? b, int length)
    {
        for (var i = 0; i < length; i++) Assert.Equal(Is(a, i) || Is(b, i), made.IsMissing(i));
        Assert.Equal(Enumerable.Range(0, length).Any(i => Is(a, i) || Is(b, i)), !Typed<T>(made).Missing.IsEmpty);
    }

    // Every length, with each kind of mask on each side.
    private static IEnumerable<(Random Random, int Length, bool[]? A, bool[]? B)> Cases()
    {
        var random = new Random(11);
        foreach (var length in Lengths)
            for (var a = 0; a < 4; a++)
                for (var b = 0; b < 4; b++)
                    yield return (random, length, Mask(random, length, a), Mask(random, length, b));
    }

    [Fact]
    public void ArithmeticOnDoublesIsAsOneValueAtATime()
    {
        foreach (var (random, length, ma, mb) in Cases())
        {
            var x = Pick(random, Doubles, length);
            var y = Pick(random, Doubles, length);
            foreach (var op in Enum.GetValues<FrameArithmetic>())
            {
                var made = FrameKernels.Arithmetic(op, FrameColumn.Doubles("", x, ma), FrameColumn.Doubles("", y, mb))!;
                AssertMissing<double>(made, ma, mb, length);
                for (var i = 0; i < length; i++)
                    if (!made.IsMissing(i))
                        Assert.Equal(Bits(Plain(op, x[i], y[i])), Bits(Typed<double>(made).Cells[i]));
            }
        }
    }

    private static double Plain(FrameArithmetic op, double a, double b) => op switch
    {
        FrameArithmetic.Add => a + b,
        FrameArithmetic.Subtract => a - b,
        FrameArithmetic.Multiply => a * b,
        _ => a / b
    };

    [Fact]
    public void AnIntBecomesTheSameDoubleAsOneValueAtATime()
    {
        foreach (var (random, length, ma, mb) in Cases())
        {
            var x = Pick(random, Longs, length);
            for (var i = 0; i < length; i += 3) x[i] = random.NextInt64(long.MinValue, long.MaxValue);
            var y = Pick(random, Doubles, length);
            var made = FrameKernels.Arithmetic(
                FrameArithmetic.Add, FrameColumn.Ints("", x, ma), FrameColumn.Doubles("", y, mb))!;
            for (var i = 0; i < length; i++)
                if (!made.IsMissing(i))
                    Assert.Equal(Bits(x[i] + y[i]), Bits(Typed<double>(made).Cells[i]));
        }
    }

    [Theory]
    [InlineData("Add")]
    [InlineData("Subtract")]
    public void AnIntThatOverflowsIsFoundWhereverItIs(string name)
    {
        var op = Enum.Parse<FrameArithmetic>(name);
        foreach (var length in Lengths.Where(n => n > 0))
            foreach (var at in new[] { 0, length / 2, length - 1 })
            {
                var x = new long[length];
                var y = new long[length];
                Assert.NotNull(FrameKernels.Arithmetic(op, FrameColumn.Ints("", x, null), FrameColumn.Ints("", y, null)));
                (x[at], y[at]) = (long.MaxValue, op == FrameArithmetic.Add ? 1 : -1);
                Assert.Null(FrameKernels.Arithmetic(op, FrameColumn.Ints("", x, null), FrameColumn.Ints("", y, null)));
                (x[at], y[at]) = (long.MinValue, op == FrameArithmetic.Add ? -1 : 1);
                Assert.Null(FrameKernels.Arithmetic(op, FrameColumn.Ints("", x, null), FrameColumn.Ints("", y, null)));
            }
    }

    private static bool Plain<T>(FrameComparison op, T a, T b) where T : System.Numerics.IComparisonOperators<T, T, bool> =>
        op switch
        {
            FrameComparison.Equal => a == b,
            FrameComparison.NotEqual => a != b,
            FrameComparison.Less => a < b,
            FrameComparison.Greater => a > b,
            FrameComparison.AtMost => a <= b,
            _ => a >= b
        };

    private static void AssertCompares<T>(FrameColumn a, FrameColumn b, T[] x, T[] y, bool[]? ma, bool[]? mb)
        where T : System.Numerics.IComparisonOperators<T, T, bool>
    {
        foreach (var op in Enum.GetValues<FrameComparison>())
        {
            var made = Typed<bool>(FrameKernels.Compare(op, a, b)!);
            Assert.True(made.Missing.IsEmpty);
            var expected = Enumerable.Range(0, x.Length).Select(i => !Is(ma, i) && !Is(mb, i) && Plain(op, x[i], y[i]));
            Assert.Equal(expected, made.Cells.ToArray());
        }
    }

    [Fact]
    public void ComparisonsAreAsOneValueAtATime()
    {
        foreach (var (random, length, ma, mb) in Cases())
        {
            var x = Pick(random, Doubles, length);
            var y = Pick(random, Doubles, length);
            AssertCompares(FrameColumn.Doubles("", x, ma), FrameColumn.Doubles("", y, mb), x, y, ma, mb);
            var i = Pick(random, Longs, length);
            var j = Pick(random, Longs, length);
            AssertCompares(FrameColumn.Ints("", i, ma), FrameColumn.Ints("", j, mb), i, j, ma, mb);
        }
    }

    // A constant is given to a loop as one cell, on either side.
    [Fact]
    public void OneCellStandsForTheSameValueInEveryRow()
    {
        var random = new Random(13);
        foreach (var length in Lengths.Where(n => n > 1))
            foreach (var kind in new[] { 0, 2 })
            {
                var x = Pick(random, Doubles, length);
                var i = Pick(random, Longs, length);
                var (d, n) = (Doubles[random.Next(Doubles.Length)], Longs[random.Next(Longs.Length)]);
                var mask = Mask(random, length, kind);
                var doubles = FrameColumn.Doubles("", x, mask);
                var ints = FrameColumn.Ints("", i, mask);

                SameAsSpread(doubles, FrameColumn.Doubles("", [d], null), length);
                SameAsSpread(ints, FrameColumn.Ints("", [n], null), length);
                SameAsSpread(ints, FrameColumn.Ints("", [3], null), length);
                SameAsSpread(doubles, FrameColumn.Ints("", [n], null), length);
                SameAsSpread(doubles, FrameColumn.Ints("", [3], null), length);
                SameAsSpread(ints, FrameColumn.Doubles("", [d], null), length);
                SameAsSpread(FrameColumn.Decimals("", [.. Enumerable.Range(1, length).Select(v => (decimal)v)], mask),
                    FrameColumn.Ints("", [3], null), length);
            }
    }

    private static void SameAsSpread(FrameColumn column, FrameColumn one, int length)
    {
        var spread = one.Repeat(length);
        foreach (var (a, b, c, d) in new[] { (column, one, column, spread), (one, column, spread, column) })
        {
            foreach (var op in Enum.GetValues<FrameArithmetic>())
                Same(() => FrameKernels.Arithmetic(op, c, d), () => FrameKernels.Arithmetic(op, a, b));
            foreach (var op in Enum.GetValues<FrameComparison>())
                Same(() => FrameKernels.Compare(op, c, d), () => FrameKernels.Compare(op, a, b));
        }
    }

    private static void Same(Func<FrameColumn?> expected, Func<FrameColumn?> made) =>
        Assert.Equal(Cells(expected), Cells(made));

    private static string Cells(Func<FrameColumn?> make)
    {
        try
        {
            return make() is { } column
                ? string.Join(' ', Enumerable.Range(0, column.Length).Select(i => column[i].ToSyntax()))
                : "none";
        }
        catch (Exception e) when (e is DivideByZeroException or OverflowException)
        {
            return e.GetType().Name;
        }
    }

    [Fact]
    public void TruthsAreCombinedAsOneValueAtATime()
    {
        var random = new Random(3);
        foreach (var length in Lengths.Where(n => n > 0))
        {
            var x = Pick(random, [true, false], length);
            var y = Pick(random, [true, false], length);
            var both = FrameKernels.Both(FrameColumn.Bools("", x, null), FrameColumn.Bools("", y, null));
            Assert.Equal(x.Zip(y, (a, b) => a && b), Typed<bool>(both).Cells.ToArray());
            var not = FrameKernels.Not(FrameColumn.Bools("", x, null))!;
            Assert.Equal(x.Select(a => !a), Typed<bool>(not).Cells.ToArray());
        }
    }

    // A summary of one group, which is what a summary of a whole frame is.
    private static SExprBase Summary(FrameSummaryKind kind, FrameColumn column)
    {
        var summariser = FrameSummariser.For(kind, column, "it", (a, b) => a, _ => 0, (_, _) => 0);
        summariser.Add(column, new int[column.Length], 1);
        return summariser.Finish(1)[0];
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void SummariesOfIntsAreAsOneValueAtATime(int mask)
    {
        var random = new Random(5);
        foreach (var length in Lengths)
        {
            var cells = Pick(random, Longs, length);
            var missing = Mask(random, length, mask);
            var column = FrameColumn.Ints("", cells, missing);
            var present = Enumerable.Range(0, length).Where(i => !Is(missing, i)).Select(i => cells[i]).ToList();
            var sum = present.Aggregate(System.Numerics.BigInteger.Zero, (s, v) => s + v);

            Assert.Equal(sum.ToString(), Summary(FrameSummaryKind.Sum, column).ToSyntax().TrimEnd('N'));
            Assert.Equal(present.Count, ((IntValue)Summary(FrameSummaryKind.Count, column)).Value);
            if (present.Count == 0)
            {
                foreach (var kind in new[] { FrameSummaryKind.Min, FrameSummaryKind.Max, FrameSummaryKind.Mean })
                    Assert.Same(NilValue.Instance, Summary(kind, column));
                continue;
            }

            Assert.Equal(present.Min(), ((IntValue)Summary(FrameSummaryKind.Min, column)).Value);
            Assert.Equal(present.Max(), ((IntValue)Summary(FrameSummaryKind.Max, column)).Value);
            var mean = (double)(Int128)sum / present.Count;
            Assert.Equal(Bits(mean), Bits(((DoubleValue)Summary(FrameSummaryKind.Mean, column)).Value));
        }
    }

    // Lists whose smallest or largest is a zero of either sign, a NaN or an infinity, among others.
    private static readonly double[][] Pools =
    [
        [0.0, -0.0], [0.0, -0.0, 1, 2], [0.0, -0.0, -1, -2], [double.NaN, 1, -1, 0.0],
        [double.NegativeInfinity], [double.PositiveInfinity], [1.5, -2.5, 3.25, 1e300, -1e300], Doubles
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void SummariesOfDoublesAreAsOneValueAtATime(int mask)
    {
        var random = new Random(7);
        foreach (var length in Lengths)
            foreach (var pool in Pools)
            {
                var cells = Pick(random, pool, length);
                var missing = Mask(random, length, mask);
                var column = FrameColumn.Doubles("", cells, missing);
                var present = Enumerable.Range(0, length).Where(i => !Is(missing, i)).Select(i => cells[i]).ToList();

                var sum = 0.0;
                foreach (var value in present) sum += value;
                Assert.Equal(Bits(sum), Bits(((DoubleValue)Summary(FrameSummaryKind.Sum, column)).Value));
                Assert.Equal(present.Count, ((IntValue)Summary(FrameSummaryKind.Count, column)).Value);

                // Of equal values the first is kept, which tells the two zeros apart, and NaN beats every number.
                foreach (var (kind, sign) in new[] { (FrameSummaryKind.Min, -1), (FrameSummaryKind.Max, 1) })
                {
                    double? held = null;
                    foreach (var value in present)
                        if (held is not { } h || double.IsNaN(value) || !double.IsNaN(h) && value.CompareTo(h) * sign > 0)
                            held = value;
                    var made = Summary(kind, column);
                    if (held is null) Assert.Same(NilValue.Instance, made);
                    else Assert.Equal(Bits(held.Value), Bits(((DoubleValue)made).Value));
                }
            }
    }

    private const string Frame = """
        (require lispish.frames :as f)
        (define n 1000)
        (define (holes k v) (if (= (mod k 7) 0) nil v))
        (define ks (apply vector (range n)))
        (define t (f/columns
          :i (map (lambda (k) (- (mod (* k 37) 101) 50)) ks)
          :ni (map (lambda (k) (holes k (mod k 13))) ks)
          :x (map (lambda (k) (double (- (mod (* k 17) 29) 14))) ks)
          :m (map (lambda (k) (* 1.25M (mod k 9))) ks)
          :s (map (lambda (k) (str "s" (mod k 5))) ks)
          :day (map (lambda (k) (new System.DateOnly 2026 (+ 1 (mod k 12)) (+ 1 (mod k 28)))) ks)))

        """;

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Frame + source).ToSyntax();
    }

    // The same expression as a column expression and as a function of each row, which is one value at a time.
    [Theory]
    [InlineData("(+ :i 1)", "(+ (get row :i) 1)")]
    [InlineData("(+ 1 :ni)", "(if (get row :ni) (+ 1 (get row :ni)) nil)")]
    [InlineData("(- :x 2)", "(- (get row :x) 2)")]
    [InlineData("(* 2.5 :i)", "(* 2.5 (get row :i))")]
    [InlineData("(- :i)", "(- (get row :i))")]
    [InlineData("(+ :i :ni 3)", "(if (get row :ni) (+ (get row :i) (get row :ni) 3) nil)")]
    [InlineData("(* :m 3)", "(* (get row :m) 3)")]
    [InlineData("(* :i 9223372036854775807)", "(* (get row :i) 9223372036854775807)")]
    [InlineData("(+ :i 9223372036854775800)", "(+ (get row :i) 9223372036854775800)")]
    [InlineData("(+ 1 2 :i)", "(+ 1 2 (get row :i))")]
    [InlineData("(> :x 0)", "(> (get row :x) 0)")]
    [InlineData("(<= 3 :x)", "(<= 3 (get row :x))")]
    [InlineData("(> :x 9007199254740993)", "(> (get row :x) 9007199254740993)")]
    [InlineData("(< :i 0.5)", "(< (get row :i) 0.5)")]
    [InlineData("(= :ni 4)", "(= (get row :ni) 4)")]
    [InlineData("(not= :s \"s1\")", "(not= (get row :s) \"s1\")")]
    [InlineData("(< 0 :i 20)", "(< 0 (get row :i) 20)")]
    [InlineData("(< :day (new System.DateOnly 2026 6 1))", "(< (.CompareTo (get row :day) (new System.DateOnly 2026 6 1)) 0)")]
    [InlineData("(and (> :x 0) (< :i 0))", "(and (> (get row :x) 0) (< (get row :i) 0))")]
    [InlineData("(not (> :x 0))", "(not (> (get row :x) 0))")]
    [InlineData("(if (> :x 0) :i :ni)", "(if (> (get row :x) 0) (get row :i) (get row :ni))")]
    [InlineData("(if (> :x 0) :x :i)", "(if (> (get row :x) 0) (get row :x) (get row :i))")]
    [InlineData("(if (> :x 0) :s \"no\")", "(if (> (get row :x) 0) (get row :s) \"no\")")]
    [InlineData("(if (> :x 0) :m nil)", "(if (> (get row :x) 0) (get row :m) nil)")]
    [InlineData("(if (> :x 0) nil nil)", "nil")]
    [InlineData("(if (> :x 0) :day (new System.DateTime 2026 1 1))",
        "(if (> (get row :x) 0) (get row :day) (new System.DateTime 2026 1 1))")]
    [InlineData("(cond (> :x 5) :i (> :x 0) :ni :else 0)",
        "(cond (> (get row :x) 5) (get row :i) (> (get row :x) 0) (get row :ni) :else 0)")]
    public void AColumnExpressionGivesWhatARowAtATimeGives(string columns, string row)
    {
        // The type as well as the values, since a column says what it holds.
        Assert.Equal("true", Eval($$"""
            (define a (f/with t :r {{columns}}))
            (define b (f/with t :r (lambda (row) {{row}})))
            (and (= (str (f/column a :r)) (str (f/column b :r))) (= (str (f/schema a)) (str (f/schema b))))
            """));
    }

    [Theory]
    [InlineData("(> :x 0)")]
    [InlineData("(> :x 1000)")]
    [InlineData("(< :x 1000)")]
    [InlineData("(and (> :x 0) (< :i 0))")]
    [InlineData("(= :ni 4)")]
    public void WhereKeepsTheRowsThatARowAtATimeKeeps(string test)
    {
        var byRow = test.Replace(":x", "(get row :x)").Replace(":ni", "(get row :ni)").Replace(":i", "(get row :i)");
        Assert.Equal("true", Eval($"(= (str (map identity (f/where t {test}))) (str (map identity (f/where t (lambda (row) {byRow})))))"));
    }
}
