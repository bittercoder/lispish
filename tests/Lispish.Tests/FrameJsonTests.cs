using Lispish;

namespace Lispish.Tests;

/// <summary>Reading a frame from JSON, or data of its shapes, and writing one as it.</summary>
public class FrameJsonTests
{
    private const string Require = "(require lispish.frames :as f)\n";

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + source);
    }

    private static string Eval(string source) => Run(source).ToSyntax();

    private static string Fails(string source) => Assert.Throws<EvalException>(() => Run(source)).Message;

    private static string Parse(string json, string options = "") =>
        $"(f/parse-json {new StringValue(json).ToSyntax()} {options})";

    private static string Csv(string frame) => ((StringValue)Run($"(f/to-csv {frame})")).Value;

    [Theory]
    [InlineData("""[{"b":"x","a":1},{"a":2,"c":true}]""", "b,a,c\nx,1,\n,2,true\n")]
    [InlineData("""[["b","a"],["x",1],[null,2]]""", "b,a\nx,1\n,2\n")]
    [InlineData("""{"columns":["b","a"],"rows":[["x",1],[null,2]]}""", "b,a\nx,1\n,2\n")]
    [InlineData("""{"b":["x",null],"a":[1,2]}""", "b,a\nx,1\n,2\n")]
    public void EachShapeIsRead(string json, string csv) => Assert.Equal(csv, Csv(Parse(json)));

    [Theory]
    [InlineData("""(list {:b "x" :a 1} {:a 2})""", "a,b\n1,x\n2,\n")]
    [InlineData("""#(#(:b :a) #("x" 1))""", "b,a\nx,1\n")]
    [InlineData("""{:columns #("b" "a") :rows #(#("x" 1))}""", "b,a\nx,1\n")]
    [InlineData("""{:b #("x") :a '(1)}""", "a,b\n1,x\n")]
    public void DataOfTheSameShapesIsRead(string data, string csv) => Assert.Equal(csv, Csv($"(f/parse-json {data})"));

    [Fact]
    public void TypesComeFromTheJson()
    {
        const string json = """[{"i":1,"d":1.5,"s":"007","b":false,"big":123456789012345678901234567890,"o":{"k":[1,"two"]},"day":"2026-12-24"}]""";
        Assert.Equal("#(:int :double :string :bool :any :any :string)",
            Eval($"(f/column (f/schema {Parse(json)}) :type)"));
        Assert.Equal("#(1 \"two\")", Eval($"(get (f/cell {Parse(json)} 0 :o) :k)"));
    }

    [Fact]
    public void TypesCanBeOverridden()
    {
        const string json = """[{"m":1.50,"day":"2026-12-24","n":"007"},{"m":null,"day":"","n":"8"}]""";
        const string options = ":types {:m :decimal :day :date :n :int}";
        Assert.Equal("#(:decimal :date :int)", Eval($"(f/column (f/schema {Parse(json, options)}) :type)"));
        Assert.Equal("m,day,n\n1.50,2026-12-24,7\n,,8\n", Csv(Parse(json, options)));
    }

    [Theory]
    [InlineData("[{\"a\":1},\n{\"a\":}]", "", "f/parse-json: line 2: ")]
    [InlineData("[\"a", "", "f/parse-json: line 1: ")]
    [InlineData("", "", "f/parse-json: line 1: ")]
    [InlineData("1", "", "f/parse-json: expected an array or an object, but was given 1")]
    [InlineData("[1]", "", "f/parse-json: expected an array of objects, or of arrays")]
    [InlineData("""[{"a":1},[2]]""", "", "f/parse-json: row 1 is not an object")]
    [InlineData("""[["a","b"],[1]]""", "", "f/parse-json: row 0 needs 2 values, one per column, but it has 1")]
    [InlineData("""[["a"],1]""", "", "f/parse-json: row 0 is not an array")]
    [InlineData("""[["a","a"]]""", "", "f/parse-json: two columns are named :a")]
    [InlineData("""{"a":1}""", "", "f/parse-json: column :a is not an array")]
    [InlineData("""{"a":[1],"b":[]}""", "", "f/parse-json: column :b needs 1 value, one per row like :a, but it has 0")]
    [InlineData("""[{"a":1,"a":2}]""", "", "f/parse-json: two columns are named :a")]
    [InlineData("""[{"a":1.5}]""", ":types {:a :int}", "f/parse-json: row 0, column :a: \"1.5\" is not of type :int")]
    [InlineData("[]", ":infer false", "f/parse-json: there is no option :infer; the options are :types")]
    public void WhatIsWrongIsSaid(string json, string options, string expected) =>
        Assert.Contains(expected, Fails(Parse(json, options)));

    [Fact]
    public void DeepNestingIsRefused() =>
        Assert.Contains("f/parse-json: line 1: ", Fails(Parse(new string('[', 100_000))));

    [Theory]
    [InlineData("", """[{"a":1,"b c":"é<\"\n"},{"a":null,"b c":""}]""")]
    [InlineData(":shape :records", """[{"a":1,"b c":"é<\"\n"},{"a":null,"b c":""}]""")]
    [InlineData(":shape :rows", """[["a","b c"],[1,"é<\"\n"],[null,""]]""")]
    [InlineData(":shape :split", """{"columns":["a","b c"],"rows":[[1,"é<\"\n"],[null,""]]}""")]
    [InlineData(":shape :columns", """{"a":[1,null],"b c":["é<\"\n",""]}""")]
    public void ToJsonWritesEachShape(string options, string json) =>
        Assert.Equal(json,
            ((StringValue)Run($"(f/to-json (f/columns :a #(1 nil) \"b c\" #(\"é<\\\"\\n\" \"\")) {options})")).Value);

    [Fact]
    public void ToJsonWritesValuesByType() =>
        Assert.Equal("""[{"d":1.0,"n":null,"m":1.50,"b":true,"day":"2026-12-24","any":["x",{"k":1}]}]""",
            ((StringValue)Run("""
                (f/to-json (f/columns :d #(1.0) :n #(##NaN) :m #(1.50M) :b #(true)
                                      :day (list (new System.DateOnly 2026 12 24)) :any (list (list :x {:k 1}))))
                """)).Value);

    [Theory]
    [InlineData("(f/to-json 1)", "f/to-json: expected a frame, but was given 1")]
    [InlineData("(f/to-json (f/columns) :shape :x)", "f/to-json: :shape is one of :records :rows :split :columns, but was given :x")]
    public void ToJsonSaysWhatIsWrong(string source, string expected) => Assert.Contains(expected, Fails(source));

    [Theory]
    [InlineData(":records")]
    [InlineData(":rows")]
    [InlineData(":split")]
    [InlineData(":columns")]
    public void AFrameComesBackFromItsJson(string shape)
    {
        var source = $$"""
            (define one (f/columns :i #(1 nil -3) :d #(1.0 0.1 nil) :s #("007" "" nil) :b #(true false nil)
                                   :day (list (new System.DateOnly 2026 12 24) nil nil)))
            (define two (f/parse-json (f/to-json one :shape {{shape}}) :types {:day :date}))

            """;
        Assert.Equal(Eval(source + "(map identity (f/schema one))"), Eval(source + "(map identity (f/schema two))"));
        Assert.Equal(Eval(source + "(map identity one)"), Eval(source + "(map identity two)"));
    }
}
