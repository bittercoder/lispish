using Lispish;

namespace Lispish.Tests;

/// <summary>f/describe, f/join, f/append, f/pivot-longer and f/pivot-wider.</summary>
// Kept source is shared by the process, and only the latest is kept, so other tests could push out what is shown.
[TestClass(DisableParallelization = true)]
public class FrameCombineTests
{
    private const string Require = "(require lispish.frames :as f)\n";

    private const string Data = """
        (define orders (f/columns :id #(1 2 3 4) :who #("ann" "bob" nil "dee") :qty #(5 6 7 8)))
        (define people (f/columns :who #("bob" "ann" "bob" nil "cat") :city #("Oslo" "Rome" "Bath" "Lima" "Kiel")))
        (define sales (f/columns :fruit #("fig" "fig" "plum") :quarter #("q1" "q2" "q2") :sold #(1 2 3)))

        """;

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + Data + source);
    }

    private static string Eval(string source) => Run(source).ToSyntax();

    private static string Column(string frame, string name) => Eval($"(f/column {frame} :{name})");

    private static string Columns(string frame) => Eval($"(f/column-names {frame})");

    private static string TypeOf(string frame, string name) =>
        Eval($"(f/cell (f/schema (f/select {frame} :{name})) 0 :type)");

    // ---- describe

    [Fact]
    public void DescribeGivesARowForEachColumn()
    {
        const string frame = """
            (f/describe (f/columns :n #(1 2 2 nil) :s #("b" "a" nil nil) :b #(true false true true)))
            """;
        Assert.Equal("#(:column :type :count :missing :distinct :mean :min :median :max)", Columns(frame));
        Assert.Equal("#(:n :s :b)", Column(frame, "column"));
        Assert.Equal("#(:int :string :bool)", Column(frame, "type"));
        Assert.Equal("#(3 2 4)", Column(frame, "count"));
        Assert.Equal("#(1 2 0)", Column(frame, "missing"));
        Assert.Equal("#(2 2 2)", Column(frame, "distinct"));
        Assert.Equal("#(1.6666666666666667 nil nil)", Column(frame, "mean"));
        Assert.Equal("#(1 \"a\" nil)", Column(frame, "min"));
        Assert.Equal("#(2.0 nil nil)", Column(frame, "median"));
        Assert.Equal("#(2 \"b\" nil)", Column(frame, "max"));
    }

    // ---- join

    private const string OnWho = "(f/join orders people :on :who";

    [Theory]
    [InlineData("", "#(1 2 2)", "#(\"Rome\" \"Oslo\" \"Bath\")")]
    [InlineData(" :how :inner", "#(1 2 2)", "#(\"Rome\" \"Oslo\" \"Bath\")")]
    [InlineData(" :how :left", "#(1 2 2 3 4)", "#(\"Rome\" \"Oslo\" \"Bath\" nil nil)")]
    [InlineData(" :how :right", "#(2 1 2 nil nil)", "#(\"Oslo\" \"Rome\" \"Bath\" \"Lima\" \"Kiel\")")]
    [InlineData(" :how :full", "#(1 2 2 3 4 nil nil)", "#(\"Rome\" \"Oslo\" \"Bath\" nil nil \"Lima\" \"Kiel\")")]
    public void KindsOfJoin(string how, string ids, string cities)
    {
        var frame = $"{OnWho}{how})";
        Assert.Equal("#(:id :who :qty :city)", Columns(frame));
        Assert.Equal(ids, Column(frame, "id"));
        Assert.Equal(cities, Column(frame, "city"));
    }

    [Fact]
    public void ARightOrFullJoinFillsTheKeyFromTheRight()
    {
        Assert.Equal("#(\"bob\" \"ann\" \"bob\" nil \"cat\")", Column($"{OnWho} :how :right)", "who"));
        Assert.Equal("#(\"ann\" \"bob\" \"bob\" nil \"dee\" nil \"cat\")", Column($"{OnWho} :how :full)", "who"));
    }

    [Theory]
    [InlineData(":semi", "#(1 2)")]
    [InlineData(":anti", "#(3 4)")]
    public void SemiAndAntiJoinsKeepOnlyTheLeft(string how, string ids)
    {
        var frame = $"{OnWho} :how {how})";
        Assert.Equal("#(:id :who :qty)", Columns(frame));
        Assert.Equal(ids, Column(frame, "id"));
    }

    [Fact]
    public void OnSeveralColumnsOrColumnsOfDifferentNames()
    {
        const string two = """
            (f/join (f/columns :a #(1 1 2) :b #("x" "y" "x") :l #(1 2 3))
                    (f/columns :a #(1 2) :b #("y" "x") :r #(10 20)) :on #(:a :b))
            """;
        Assert.Equal("#(2 3)", Column(two, "l"));
        Assert.Equal("#(10 20)", Column(two, "r"));

        const string renamed = "(f/join orders (f/rename people :who :name) :on {:who :name} :how :full)";
        Assert.Equal("#(:id :who :qty :city)", Columns(renamed));
        Assert.Equal("#(\"ann\" \"bob\" \"bob\" nil \"dee\" nil \"cat\")", Column(renamed, "who"));
    }

    [Fact]
    public void ColumnsOfTheSameNameAreToldApart()
    {
        const string frame = "(f/join orders (f/columns :id #(1) :qty #(9) :who #(\"z\")) :on :id)";
        Assert.Equal("#(:id :who :qty :qty-right :who-right)", Columns(frame));
        Assert.Equal("#(9)", Column(frame, "qty-right"));
        Assert.Equal("#(:id :who :qty :qty_2 :who_2)",
            Columns("(f/join orders (f/columns :id #(1) :qty #(9) :who #(\"z\")) :on :id :suffix \"_2\")"));
    }

    [Theory]
    [InlineData("#(1 2 3)", "#(1.0 2.5 3.0)", 2)]
    [InlineData("#(1 2 3)", "#(1.00M 2.5M 3M)", 2)]
    [InlineData("#(0.1 2.5 3.0)", "#(0.1M 2.50M 4M)", 2)]
    [InlineData("#(1 2 3)", "(list 1 2.5M \"x\")", 1)]
    [InlineData("#(1.0 System.Double:NaN nil)", "#(1.0 System.Double:NaN nil)", 1)]
    [InlineData("(list (new System.DateOnly 2026 1 2))", "(list (new System.DateTime 2026 1 2))", 1)]
    [InlineData("#(nil nil)", "#(1 2)", 0)]
    public void KeysOfDifferentNumberTypesMatchAndMissingOnesNever(string left, string right, int matches) =>
        Assert.Equal(matches.ToString(), Eval(
            $"(count (f/join (f/columns :k {left}) (f/columns :k {right}) :on :k))"));

    [Fact]
    public void AJoinWithNoRowsKeepsItsColumns() => Assert.Equal("#(:id :who :qty :city)",
        Columns("(f/join (f/where orders false) people :on :who)"));

    [Theory]
    [InlineData("(f/join orders people)", "f/join needs :on, the columns to match, such as :on :id", "(f/join orders people)")]
    [InlineData("(f/join orders people :on :city)", "f/join: the left frame has no column :city; its columns are :id :who :qty", ":city")]
    [InlineData("(f/join orders people :on :id)", "f/join: the right frame has no column :id; its columns are :who :city", ":id")]
    [InlineData("(f/join orders people :on {:id :who})", "f/join cannot match :id, an int column, with :who, a string column", ":id")]
    [InlineData("(f/join orders people :on :who :how :outer)", "f/join: :how is :inner, :left, :right, :full, :semi or :anti, but was given :outer", ":outer")]
    [InlineData("(f/join orders people :on :who :kind :left)", "f/join: there is no option :kind; the options are :on :how :suffix", ":kind")]
    [InlineData("(f/join orders 5 :on :who)", "f/join: expected a frame, but was given 5", "5")]
    [InlineData("(f/join (f/columns :id #(1) :qty #(1) :qty-right #(1)) orders :on :id)", "f/join: two columns would be named :qty-right", "orders")]
    public void MistakesInAJoin(string source, string message, string underlined) => Mistake(source, message, underlined);

    private static void Mistake(string source, string message, string underlined)
    {
        var error = FrameErrors.Of(Require + Data + source);
        Assert.Contains(message, error.Message);
        Assert.Equal(underlined, error.Underlined);
    }

    // ---- append

    [Fact]
    public void AppendPutsRowsUnderOneAnotherByColumnName()
    {
        const string frame = """
            (f/append (f/columns :a #(1) :b #("x")) (f/columns :b #("y") :c #(true)) (f/columns :a #(3)))
            """;
        Assert.Equal("#(:a :b :c)", Columns(frame));
        Assert.Equal("#(1 nil 3)", Column(frame, "a"));
        Assert.Equal("#(\"x\" \"y\" nil)", Column(frame, "b"));
        Assert.Equal("#(nil true nil)", Column(frame, "c"));
        Assert.Equal(":int", TypeOf(frame, "a"));
    }

    [Theory]
    [InlineData("#(1)", "#(2.5)", "#(1.0 2.5)", ":double")]
    [InlineData("#(1)", "#(2.5M)", "#(1M 2.5M)", ":decimal")]
    [InlineData("#(1.5)", "#(2.5M)", "#(1.5 2.5M)", ":any")]
    [InlineData("#(1)", "#(\"a\")", "#(1 \"a\")", ":any")]
    [InlineData("#(nil)", "#(2)", "#(nil 2)", ":int")]
    [InlineData("#(nil)", "#(nil)", "#(nil nil)", ":any")]
    public void AppendWidensTypes(string first, string second, string values, string type)
    {
        var frame = $"(f/append (f/columns :x {first}) (f/columns :x {second}))";
        Assert.Equal(values, Column(frame, "x"));
        Assert.Equal(type, TypeOf(frame, "x"));
    }

    [Fact]
    public void AppendingOneFrameGivesIt() => Assert.Equal("true", Eval("(= (f/append orders) orders)"));

    [Fact]
    public void WhatIsAppendedMustBeFrames() =>
        Mistake("(f/append orders people 7)", "f/append: expected a frame, but was given 7", "7");

    // ---- pivot-longer

    private const string Wide = "(f/columns :fruit #(\"fig\" \"plum\") :q1 #(1 nil) :q2 #(2.5 3.0))";

    [Fact]
    public void PivotLongerPutsColumnsIntoRows()
    {
        var frame = $"(f/pivot-longer {Wide} #(:q1 :q2) :names-to :quarter :values-to :sold)";
        Assert.Equal("#(:fruit :quarter :sold)", Columns(frame));
        Assert.Equal("#(\"fig\" \"fig\" \"plum\" \"plum\")", Column(frame, "fruit"));
        Assert.Equal("#(\"q1\" \"q2\" \"q1\" \"q2\")", Column(frame, "quarter"));
        Assert.Equal("#(1.0 2.5 nil 3.0)", Column(frame, "sold"));
        Assert.Equal("#(:fruit :name :value)", Columns($"(f/pivot-longer {Wide} #(:q1 :q2))"));
    }

    [Theory]
    [InlineData("(f/pivot-longer orders #(:nope))", "f/pivot-longer: there is no column :nope", ":nope")]
    [InlineData("(f/pivot-longer orders :qty)", "f/pivot-longer: expected a vector of column names, as #(:q1 :q2), but was given :qty", ":qty")]
    [InlineData("(f/pivot-longer orders #(:qty) :names-to 5)", "f/pivot-longer: a column name is a keyword or a string, but was given 5", "5")]
    [InlineData("(f/pivot-longer orders #())", "f/pivot-longer needs at least one column to turn into rows", "#()")]
    [InlineData("(f/pivot-longer orders #(:qty) :names-to :who)", "f/pivot-longer: two columns would be named :who", ":who")]
    public void MistakesInPivotLonger(string source, string message, string underlined) =>
        Mistake(source, message, underlined);

    // ---- pivot-wider

    [Fact]
    public void PivotWiderPutsRowsIntoColumns()
    {
        const string frame = "(f/pivot-wider sales :names-from :quarter :values-from :sold)";
        Assert.Equal("#(:fruit :q1 :q2)", Columns(frame));
        Assert.Equal("#(\"fig\" \"plum\")", Column(frame, "fruit"));
        Assert.Equal("#(1 nil)", Column(frame, "q1"));
        Assert.Equal("#(2 3)", Column(frame, "q2"));
        Assert.Equal(":int", TypeOf(frame, "q1"));
    }

    [Theory]
    [InlineData(":sum", "#(3 nil)", "#(3 3)")]
    [InlineData(":count", "#(2 nil)", "#(1 1)")]
    [InlineData(":max", "#(2 nil)", "#(3 3)")]
    [InlineData(":last", "#(2 nil)", "#(3 3)")]
    [InlineData("(=> xs (count xs))", "#(2 nil)", "#(1 1)")]
    public void PivotWiderCombinesRepeats(string how, string first, string second)
    {
        var frame = "(f/pivot-wider (f/columns :f #(\"a\" \"a\" \"a\" \"b\") :q #(\"x\" \"x\" \"y\" \"y\") "
            + $":n #(1 2 3 3)) :names-from :q :values-from :n :combine {how})";
        Assert.Equal(first, Column(frame, "x"));
        Assert.Equal(second, Column(frame, "y"));
    }

    [Fact]
    public void NamesThatAreNotTextAreWrittenAsTheyShow() => Assert.Equal("#(:2025 :2026)",
        Columns("(f/pivot-wider (f/columns :y #(2025 2026) :n #(1 2)) :names-from :y :values-from :n)"));

    [Theory]
    [InlineData("(f/pivot-wider (f/append sales sales) :names-from :quarter :values-from :sold)",
        "f/pivot-wider: more than one row has :fruit \"fig\" and :quarter \"q1\"",
        "(f/pivot-wider (f/append sales sales) :names-from :quarter :values-from :sold)")]
    [InlineData("(f/pivot-wider sales :values-from :sold)", "f/pivot-wider needs :names-from, the column that holds the names",
        "(f/pivot-wider sales :values-from :sold)")]
    [InlineData("(f/pivot-wider sales :names-from :nope :values-from :sold)", "f/pivot-wider: there is no column :nope", ":nope")]
    [InlineData("(f/pivot-wider sales :names-from :quarter :values-from :sold :combine :avg)",
        "f/pivot-wider: :combine is a function or :sum, :mean, :min, :max, :median, :count, :first or :last, but was given :avg", ":avg")]
    [InlineData("(f/pivot-wider (f/columns :k #(nil) :v #(1)) :names-from :k :values-from :v)",
        "f/pivot-wider: :k is missing in a row, so there is no name for its column", ":k")]
    public void MistakesInPivotWider(string source, string message, string underlined) =>
        Mistake(source, message, underlined);

    [Fact]
    public void ABigJoinIsQuick()
    {
        const string source = """
            (define a (f/columns :k (range 100000) :a (range 100000)))
            (define b (f/columns :k (range 100000) :b (range 100000)))
            (count (f/join a b :on :k))
            """;
        Assert.Equal("100000", Eval(source));
    }
}
