using System.Globalization;
using Lispish;

namespace Lispish.Tests;

/// <summary>Reading a frame from CSV text and writing one as it, and how the types of text are told.</summary>
public class FrameCsvTests
{
    private const string Require = "(require lispish.frames :as f)\n";

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + source);
    }

    private static string Eval(string source) => Run(source).ToSyntax();

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Run(source)).Message;

    // A string as a Lispish literal writes it.
    private static string Quote(string text) => new StringValue(text).ToSyntax();

    private static string Parse(string csv, string options = "") => $"(f/parse-csv {Quote(csv)} {options})";

    private static string Column(string csv, string name, string options = "") =>
        Eval($"(f/column {Parse(csv, options)} :{name})");

    private static string Type(string csv, string options = "") =>
        Eval($"(f/column (f/schema {Parse(csv, options)}) :type)");

    [Fact]
    public void AHeaderAndRowsMakeAFrame()
    {
        Assert.Equal("#<frame 2 rows :name :age>", Eval(Parse("name,age\nann,41\nbob,7\n")));
        Assert.Equal("#(41 7)", Column("name,age\r\nann,41\r\nbob,7", "age"));
        Assert.Equal("#(\"ann\" \"bob\")", Column("name,age\rann,41\rbob,7\r", "name"));
    }

    [Fact]
    public void QuotedFieldsHoldSeparatorsQuotesAndLines() =>
        Assert.Equal("#(\"a,b\" \"say \\\"hi\\\"\" \"one\\ntwo\")",
            Column("x\n\"a,b\"\n\"say \"\"hi\"\"\"\n\"one\ntwo\"\n", "x"));

    [Fact]
    public void AnUnquotedEmptyFieldIsMissingAndAQuotedOneIsEmptyText()
    {
        Assert.Equal("#(nil \"\" \"a\")", Column("x,y\n,1\n\"\",2\na,3\n", "x"));
        Assert.Equal("#(nil nil 1)", Column("x,y\n,1\n\"\",2\n1,3\n", "x"));
    }

    [Fact]
    public void ABlankLineIsSkippedUnlessThereIsOneColumn()
    {
        Assert.Equal("#<frame 2 rows :a :b>", Eval(Parse("\na,b\n1,2\n\n3,4\n\n")));
        Assert.Equal("#(1 nil 2)", Column("a\n1\n\n2\n", "a"));
    }

    [Fact]
    public void AByteOrderMarkAndSpacesAroundNamesAreDropped() =>
        Assert.Equal("#(:a :b)", Eval($"(f/column-names {Parse("\uFEFFa, b \n1,2")})"));

    [Fact]
    public void NamesThatAreEmptyOrRepeatedAreMadeDifferent() =>
        Assert.Equal("#(:column1 :a :a_2 :a_3)", Eval($"(f/column-names {Parse(",a,a,a\n1,2,3,4")})"));

    [Theory]
    [InlineData("1\n-2\n0", ":int", "#(1 -2 0)")]
    [InlineData("1.5\n2\n-0.25", ":double", "#(1.5 2.0 -0.25)")]
    [InlineData("1e3\n2E-1", ":double", "#(1000.0 0.2)")]
    [InlineData("true\nFALSE\nTrue", ":bool", "#(true false true)")]
    [InlineData("007\n12", ":string", "#(\"007\" \"12\")")]
    [InlineData("00.5\n1", ":string", "#(\"00.5\" \"1\")")]
    [InlineData("+44\n1", ":string", "#(\"+44\" \"1\")")]
    [InlineData("1,5", ":string", "#(\"1,5\")")]
    [InlineData("12345678901234567890\n1", ":string", "#(\"12345678901234567890\" \"1\")")]
    [InlineData("1e400", ":string", "#(\"1e400\")")]
    [InlineData("2026-13-01", ":string", "#(\"2026-13-01\")")]
    [InlineData("1\nx", ":string", "#(\"1\" \"x\")")]
    public void TextIsTypedByWhatEveryCellIs(string cells, string type, string values)
    {
        // Quoted, so that a comma stays in its cell.
        var csv = "x\n" + string.Join("\n", cells.Split('\n').Select(c => "\"" + c + "\""));
        Assert.Equal($"#({type})", Type(csv));
        Assert.Equal(values, Column(csv, "x"));
    }

    [Fact]
    public void DatesAreToldByTheirIsoForm()
    {
        Assert.Equal("#(:date)", Type("x\n2026-12-24\n\n2026-01-02"));
        Assert.Equal("24", Eval($"(.Day (f/cell {Parse("x\n2026-12-24")} 0 :x))"));
        Assert.Equal("13", Eval($"(.Hour (f/cell {Parse("x\n2026-12-24 13:05\n2026-12-24T01:02:03.5")} 0 :x))"));
    }

    [Fact]
    public void NumbersAreReadTheSameInEveryCulture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            Assert.Equal("#(1.5)", Column("x\n1.5", "x"));
            Assert.Equal("\"x,y\\n1.5,2026-12-24\\n\"",
                Eval("(f/to-csv (f/columns :x #(1.5) :y (list (new System.DateOnly 2026 12 24))))"));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void TypesOverridesWhatWouldBeInferred()
    {
        const string csv = "a,b,c,d\n007,1,1.50,x\n,2,2,y";
        const string options = ":types {:a :int \"b\" :string :c :decimal}";
        Assert.Equal("#(:int :string :decimal :string)", Type(csv, options));
        Assert.Equal("#(7 nil)", Column(csv, "a", options));
        Assert.Equal("#(1.50M 2M)", Column(csv, "c", options));
    }

    [Fact]
    public void InferFalseKeepsEveryColumnAsText()
    {
        Assert.Equal("#(:string :string)", Type("a,b\n1,true", ":infer false"));
        Assert.Equal("#(:int :string)", Type("a,b\n1,true", ":infer false :types {:a :int}"));
    }

    [Theory]
    [InlineData("a\tb\n1\t\"x\ty\"", "\"\\t\"")]
    [InlineData("a|b\n1|x\ty", "#\\|")]
    public void AnySeparatorCanBeGiven(string csv, string separator) =>
        Assert.Equal("#(\"x\\ty\")", Column(csv, "b", ":separator " + separator));

    [Theory]
    [InlineData("a,b\n1,2\n3", "", "f/parse-csv: line 3 has 1 field, but the header has 2")]
    [InlineData("a\n1\n2,3", "", "f/parse-csv: line 3 has 2 fields, but the header has 1")]
    [InlineData("a\n\"one\ntwo\"\n\"three\n4", "", "f/parse-csv: line 4: a quoted field is never closed")]
    [InlineData("a,b\n\"x\"y,2", "", "f/parse-csv: line 2: a quoted field has \"y\" after its closing quote")]
    [InlineData("a\n1\nx", ":types {:a :int}", "f/parse-csv: line 3, column :a: \"x\" is not of type :int")]
    [InlineData("a\n1", ":types {:b :int}", "f/parse-csv: there is no column :b; the columns are :a")]
    [InlineData("a\n1", ":types {:a :money}", "f/parse-csv: a type is one of :int :double :decimal :string :bool :date, but was given :money")]
    [InlineData("a\n1", ":separator \"ab\"", "f/parse-csv: :separator is one character")]
    [InlineData("a\n1", ":separator \"\\\"\"", "f/parse-csv: :separator is one character")]
    [InlineData("a\n1", ":delimiter \",\"", "f/parse-csv: there is no option :delimiter; the options are :separator :types :infer")]
    [InlineData("a\n1", ":infer", "f/parse-csv: the option :infer has no value")]
    public void WhatIsWrongIsSaidWithItsLine(string csv, string options, string expected) =>
        Assert.Contains(expected, Fails(Parse(csv, options)));

    [Fact]
    public void ParseCsvNeedsText() => Assert.Contains("f/parse-csv: expected the text as a string, but was given 1", Fails("(f/parse-csv 1)"));

    [Fact]
    public void EmptyTextIsAFrameOfNothing() => Assert.Equal("#<frame 0 rows>", Eval(Parse("")));

    [Fact]
    public void ToCsvQuotesWhatNeedsIt() =>
        Assert.Equal("a,\"b,c\",d\n1,\"say \"\"hi\"\"\",\" x\"\n,\"\",\"one\ntwo\"\n",
            ((StringValue)Run("""(f/to-csv (f/columns :a #(1 nil) "b,c" #("say \"hi\"" "") :d #(" x" "one\ntwo")))""")).Value);

    [Fact]
    public void ToCsvTakesASeparator() =>
        Assert.Equal("\"a\\tb\\n1\\tx,y\\n\"", Eval("""(f/to-csv (f/columns :a #(1) :b #("x,y")) :separator "\t")"""));

    [Theory]
    [InlineData("(f/columns :i #(1 nil -3) :d #(1.0 0.1 nil) :s #(\"007\" \"\" nil) :b #(true false nil))")]
    [InlineData("(f/columns :d #(##NaN ##Inf 1e300))")]
    [InlineData("(f/columns :only #(nil \"a\" nil))")]
    [InlineData("(f/columns :day (list (new System.DateOnly 2026 12 24) nil) :at (list (new System.DateTime 2026 12 24) (new System.DateTime 2026 1 2 3 4 5 6)))")]
    public void AFrameComesBackFromItsCsv(string frame)
    {
        var source = $"(define one {frame})\n(define two (f/parse-csv (f/to-csv one)))\n";
        Assert.Equal(Eval(source + "(f/schema one)"), Eval(source + "(f/schema two)"));
        Assert.Equal(Eval(source + "(map identity (f/schema one))"), Eval(source + "(map identity (f/schema two))"));
        Assert.Equal(Eval(source + "(f/to-csv one)"), Eval(source + "(f/to-csv two)"));
        Assert.Equal(Eval(source + "(f/shape one)"), Eval(source + "(f/shape two)"));
    }

    [Fact(Timeout = 30_000)]
    public async Task HostileTextDoesNotHang() => await Task.Run(() =>
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll(Require);
        evaluator.EvalAll("(define open (str \"a\\n\\\"\" (new System.String #\\x 2000000)))");
        Assert.Contains("is not closed", Assert.Throws<EvalException>(() => evaluator.EvalAll("(f/parse-csv open)")).Message);
        // Many names alike.
        evaluator.EvalAll("(f/parse-csv (str (new System.String #\\, 100000) \"\\n\"))");
    }, TestContext.Current.CancellationToken);
}
