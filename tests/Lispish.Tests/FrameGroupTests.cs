using Lispish;

namespace Lispish.Tests;

/// <summary>f/group-by and f/agg.</summary>
// Kept source is shared by the process, and only the latest is kept, so other tests could push out what is shown.
[TestClass(DisableParallelization = true)]
public class FrameGroupTests
{
    private const string Require = "(require lispish.frames :as f)\n";

    private const string Sales = """
        (define sales (f/columns
          :region #("north" "south" "north" nil "south" "north")
          :fruit #("apple" "apple" "pear" "fig" "apple" "apple")
          :units #(3 1 nil 8 1 5)
          :price #(2.0 4.0 1.0 nil 4.0 3.0)
          :day (list (new System.DateOnly 2026 1 2) (new System.DateOnly 2026 2 3) nil (new System.DateOnly 2027 3 4)
                     (new System.DateOnly 2026 1 1) (new System.DateOnly 2026 1 9))))

        """;

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + Sales + source);
    }

    private static string Eval(string source) => Run(source).ToSyntax();

    private static string Column(string frame, string name) => Eval($"(f/column {frame} :{name})");

    private static string Columns(string frame) => Eval($"(f/column-names {frame})");

    private static string TypeOf(string frame, string name) =>
        Eval($"(f/cell (f/schema (f/select {frame} :{name})) 0 :type)");

    [Fact]
    public void GroupsComeInTheOrderTheyFirstAppear()
    {
        const string frame = "(f/agg (f/group-by sales :region) :n (count))";
        Assert.Equal("#(:region :n)", Columns(frame));
        Assert.Equal("#(\"north\" \"south\" nil)", Column(frame, "region"));
        Assert.Equal("#(3 2 1)", Column(frame, "n"));
    }

    [Fact]
    public void SeveralKeys()
    {
        const string frame = "(f/agg (f/group-by sales :region :fruit) :n (count))";
        Assert.Equal("#(\"north\" \"south\" \"north\" nil)", Column(frame, "region"));
        Assert.Equal("#(\"apple\" \"apple\" \"pear\" \"fig\")", Column(frame, "fruit"));
        Assert.Equal("#(2 2 1 1)", Column(frame, "n"));
    }

    [Fact]
    public void AComputedKeyIsANameAndAnExpression()
    {
        const string frame = "(f/agg (f/group-by sales (:year (and :day (.Year :day)))) :n (count))";
        Assert.Equal("#(2026 nil 2027)", Column(frame, "year"));
        Assert.Equal("#(4 1 1)", Column(frame, "n"));
        Assert.Equal("#(:big :fruit :n)", Columns("(f/agg (f/group-by sales (:big (> :units 2)) \"fruit\") :n (count))"));
    }

    [Theory]
    [InlineData("(count)", "#(3 2 1)", ":int")]
    [InlineData("(count :units)", "#(2 2 1)", ":int")]
    [InlineData("(sum :units)", "#(8 2 8)", ":int")]
    [InlineData("(sum :price)", "#(6.0 8.0 0.0)", ":double")]
    [InlineData("(mean :units)", "#(4.0 1.0 8.0)", ":double")]
    [InlineData("(mean :price)", "#(2.0 4.0 nil)", ":double")]
    [InlineData("(min :units)", "#(3 1 8)", ":int")]
    [InlineData("(max :price)", "#(3.0 4.0 nil)", ":double")]
    [InlineData("(max :fruit)", "#(\"pear\" \"apple\" \"fig\")", ":string")]
    [InlineData("(median :units)", "#(4.0 1.0 8.0)", ":double")]
    [InlineData("(median :price)", "#(2.0 4.0 nil)", ":double")]
    [InlineData("(n-distinct :fruit)", "#(2 1 1)", ":int")]
    [InlineData("(n-distinct :price)", "#(3 1 0)", ":int")]
    [InlineData("(first :units)", "#(3 1 8)", ":int")]
    [InlineData("(last :price)", "#(3.0 4.0 nil)", ":double")]
    [InlineData("(sum (* :units :price))", "#(21.0 8.0 0.0)", ":double")]
    [InlineData("(- (max :units) (min :units))", "#(2 0 0)", ":int")]
    [InlineData("(/ (sum :units) (count))", "#(2.6666666666666665 1.0 8.0)", ":double")]
    [InlineData("(sum (- :units (mean :units)))", "#(0.0 0.0 0.0)", ":double")]
    [InlineData("(if (> (count) 2) (sum :units) 0)", "#(8 0 0)", ":int")]
    [InlineData("(let (total (sum :units) n (count)) (+ total n))", "#(11 4 9)", ":int")]
    [InlineData("(-> :units (+ 1) (sum))", "#(10 4 9)", ":int")]
    [InlineData("(str (first :fruit) \"!\")", "#(\"apple!\" \"apple!\" \"fig!\")", ":string")]
    public void Summaries(string expression, string values, string type)
    {
        var frame = $"(f/agg (f/group-by sales :region) :x {expression})";
        Assert.Equal(values, Column(frame, "x"));
        Assert.Equal(type, TypeOf(frame, "x"));
    }

    [Fact]
    public void SummariesOfDatesAndDecimals()
    {
        Assert.Equal("2027", Eval("(.Year (f/cell (f/agg sales :x (max :day)) 0 :x))"));
        const string money = "(f/agg (f/columns :m #(1.10M 2.20M nil 3M)) :s (sum :m) :a (mean :m) :d (median :m))";
        Assert.Equal("#(6.30M)", Column(money, "s"));
        Assert.Equal("#(2.10M)", Column(money, "a"));
        Assert.Equal("#(2.20M)", Column(money, "d"));
    }

    [Fact]
    public void AnIntSumThatOverflowsIsABigInteger() => Assert.Equal("#(18446744073709551614N)",
        Column("(f/agg (f/columns :x #(9223372036854775807 9223372036854775807)) :s (sum :x))", "s"));

    [Fact]
    public void NotANumberSpreadsThroughASummary()
    {
        const string frame = "(f/agg (f/columns :x #(1.0 System.Double:NaN 2.0)) :a (min :x) :b (max :x) :c (median :x))";
        Assert.Equal("#(##NaN)", Column(frame, "a"));
        Assert.Equal("#(##NaN)", Column(frame, "b"));
        Assert.Equal("#(##NaN)", Column(frame, "c"));
    }

    [Fact]
    public void WithoutGroupsTheWholeFrameIsSummarised()
    {
        const string frame = "(f/agg sales :n (count) :units (sum :units))";
        Assert.Equal("#(:n :units)", Columns(frame));
        Assert.Equal("#(6)", Column(frame, "n"));
        Assert.Equal("#(18)", Column(frame, "units"));
    }

    [Fact]
    public void AnEmptyFrameSummarisesToOneRowAndAnEmptyGroupingToNone()
    {
        const string none = "(f/where sales false)";
        var all = $"(f/agg {none} :n (count) :s (sum :units) :m (mean :units) :d (n-distinct :units) :f (first :units))";
        Assert.Equal("#(0)", Column(all, "n"));
        Assert.Equal("#(0)", Column(all, "s"));
        Assert.Equal("#(nil)", Column(all, "m"));
        Assert.Equal("#(0)", Column(all, "d"));
        Assert.Equal("#(nil)", Column(all, "f"));
        var grouped = $"(f/agg (f/group-by {none} :region) :n (count))";
        Assert.Equal("#()", Column(grouped, "n"));
        Assert.Equal("#(:region :n)", Columns(grouped));
    }

    [Fact]
    public void AFunctionOfTheProgramsGetsTheGroupsValues() => Assert.Equal("#(2 0 0)", Eval(
        "(define (spread xs) (let (ys (filter (=> x (not (nil? x))) xs)) (- (apply max ys) (apply min ys))))\n"
        + "(f/column (f/agg (f/group-by sales :region) :x (spread :units)) :x)"));

    [Fact]
    public void AFunctionGetsEveryValueWithTheMissingOnesAndSeveralColumnsInStep()
    {
        Assert.Equal("#(\"3 nil 5\" \"1 1\" \"8\")", Column(
            "(f/agg (f/group-by sales :region) :x (join \" \" (map (=> v (if (nil? v) \"nil\" (str v))) :units)))", "x"));
        Assert.Equal("#(3 2 1)", Eval(
            "(define (pairs a b) (count (map list a b)))\n(f/column (f/agg (f/group-by sales :region) :x (pairs :units :price)) :x)"));
        Assert.Equal("#(4 3 2)", Eval(
            "(define (plus xs n) (+ (count xs) n))\n(f/column (f/agg (f/group-by sales :region) :x (plus :units 1)) :x)"));
    }

    [Fact]
    public void AProgramsOwnMeanIsCalled() => Assert.Equal("#(3 2 1)", Eval(
        "(define (mean xs) (count xs))\n(f/column (f/agg (f/group-by sales :region) :x (mean :units)) :x)"));

    [Fact]
    public void ALaterSummaryCannotUseAnEarlierOne() => Assert.Contains("there is no column :a",
        FrameErrors.Of(Require + Sales + "(f/agg sales :a (count) :b (+ :a 1))").Message);

    [Theory]
    [InlineData("(f/agg sales :x :units)", "f/agg: :units has a value in every row, but a summary needs one value for each group. Summarise it, as (sum :units)", ":units")]
    [InlineData("(f/agg sales :x (+ :units 1))", ":units has a value in every row", ":units")]
    [InlineData("(f/agg sales :x (sum :fruit))", "sum needs numbers, but :fruit is a string column", ":fruit")]
    [InlineData("(f/agg sales :x (mean :day))", "mean needs numbers, but :day is a date column", ":day")]
    [InlineData("(f/agg sales :x (sum :nope))", "f/agg: there is no column :nope", ":nope")]
    [InlineData("(f/agg sales :x (sum :units :price))", "sum takes one column or expression, but was given 2", ":price")]
    [InlineData("(f/agg sales :x)", "f/agg takes a name and a summary in pairs, but :x has no summary", ":x")]
    [InlineData("(f/agg (f/group-by sales :region) :region (count))", "f/agg: two columns are named :region", ":region")]
    [InlineData("(f/agg sales :a (count) :a (count))", "f/agg: two columns are named :a", ":a")]
    [InlineData("(f/group-by sales)", "f/group-by takes a frame, then the columns to group by", "(f/group-by sales)")]
    [InlineData("(f/group-by sales :nope)", "f/group-by: there is no column :nope", ":nope")]
    [InlineData("(f/group-by sales (+ :units 1))", "a computed key needs a name, written (:name expression)", "(+ :units 1)")]
    [InlineData("(f/group-by sales :region :region)", "f/group-by: two columns are named :region", ":region")]
    [InlineData("(f/where (f/group-by sales :region) (> :units 1))", "f/where: expected a frame, but was given a grouped frame", "(f/group-by sales :region)")]
    [InlineData("(f/agg 5 :n (count))", "f/agg: expected a frame or a grouped frame, but was given 5", "5")]
    [InlineData("(f/group-by 5 :a)", "f/group-by: expected a frame, but was given 5", "5")]
    public void Mistakes(string source, string message, string underlined)
    {
        var error = FrameErrors.Of(Require + Sales + source);
        Assert.Contains(message, error.Message);
        Assert.Equal(underlined, error.Underlined);
    }

    [Fact]
    public void AGroupedFrameIsAValueThatCanBeShared()
    {
        const string grouped = "(define g (f/group-by sales :region))\n";
        Assert.Equal("#<grouped frame by :region, 3 groups, 6 rows>", Eval(grouped + "g"));
        Assert.Equal("true", Eval(grouped + "(immutable? g)"));
        Assert.Equal("true", Eval(grouped + "(f/grouped? g)"));
        Assert.Equal("false", Eval(grouped + "(f/frame? g)"));
        Assert.Equal("true", Eval(grouped + "(= g (f/group-by sales :region))"));
    }

    [Fact]
    public void AGroupedFrameShowsItsRowsAndItsGroups()
    {
        using var evaluator = new Evaluator();
        Display Show(string source) => evaluator.DisplayOf(evaluator.EvalAll(Require + Sales + source))!;

        var shown = Show("(f/group-by sales :region :fruit)");
        Assert.Contains("6 rows, 5 columns, grouped by :region :fruit, 4 groups", shown.PlainText);
        var cut = Show("(show-frame (f/group-by sales :region) :limit 1)");
        Assert.Contains("showing 1 of 6 rows, 5 columns, grouped by :region, 3 groups", cut.PlainText);
        Assert.Contains("\"note\":\"grouped by :region, 3 groups\"",
            cut.Bundle.Single(e => e.Key == "application/x-lispish-table").Value);
    }

    [Fact]
    public void AMillionRowsGroupInTime()
    {
        const string source = """
            (define n 1000000)
            (define big (f/with (f/columns :v (range n)) :k (mod :v 1000)))
            (define out (f/agg (f/group-by big :k) :n (count) :s (sum :v) :m (mean :v) :hi (max :v)))
            (list (first (f/shape out)) (f/cell out 0 :s))
            """;
        Assert.Equal("(1000 499500000)", Eval(source));
    }
}
