using Lispish;

namespace Lispish.Tests;

/// <summary>The verbs that give a frame with other rows or columns.</summary>
public class FrameVerbTests
{
    private const string Require = "(require lispish.frames :as f)\n";

    private const string People = """
        (define people (f/columns
          :name #("cat" "ann" "bob" "dan" "eve")
          :team #("b" "a" "b" "a" nil)
          :age #(30 nil 25 30 41)))

        """;

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + People + source);
    }

    private static string Eval(string source) => Run(source).ToSyntax();

    private static string Names(string frame) => Eval($"(f/column {frame} :name)");

    private static string Columns(string frame) => Eval($"(f/column-names {frame})");

    [Theory]
    [InlineData("(f/where people (> :age 26))", "#(\"cat\" \"dan\" \"eve\")")]
    [InlineData("(f/where people :team)", "#(\"cat\" \"ann\" \"bob\" \"dan\")")]
    [InlineData("(f/where people false)", "#()")]
    [InlineData("(f/head people 2)", "#(\"cat\" \"ann\")")]
    [InlineData("(f/head people 9)", "#(\"cat\" \"ann\" \"bob\" \"dan\" \"eve\")")]
    [InlineData("(f/head people 0)", "#()")]
    [InlineData("(f/tail people 2)", "#(\"dan\" \"eve\")")]
    [InlineData("(f/distinct people :team)", "#(\"cat\" \"ann\" \"eve\")")]
    [InlineData("(f/distinct people :team :age)", "#(\"cat\" \"ann\" \"bob\" \"dan\" \"eve\")")]
    [InlineData("(f/distinct (f/columns :name #(\"a\" \"a\" nil nil)))", "#(\"a\" nil)")]
    [InlineData("(f/drop-missing people)", "#(\"cat\" \"bob\" \"dan\")")]
    [InlineData("(f/drop-missing people :age)", "#(\"cat\" \"bob\" \"dan\" \"eve\")")]
    [InlineData("(-> people (f/where (> :age 26)) (f/sort-by :name) (f/head 2))", "#(\"cat\" \"dan\")")]
    public void Rows(string frame, string names) => Assert.Equal(names, Names(frame));

    // A missing value goes last whichever way round the sort is, and rows that tie stay as they were.
    [Theory]
    [InlineData(":name", "#(\"ann\" \"bob\" \"cat\" \"dan\" \"eve\")")]
    [InlineData("(desc :name)", "#(\"eve\" \"dan\" \"cat\" \"bob\" \"ann\")")]
    [InlineData(":age", "#(\"bob\" \"cat\" \"dan\" \"eve\" \"ann\")")]
    [InlineData("(desc :age)", "#(\"eve\" \"cat\" \"dan\" \"bob\" \"ann\")")]
    [InlineData(":team (desc :age)", "#(\"dan\" \"ann\" \"cat\" \"bob\" \"eve\")")]
    [InlineData("(desc :team) :name", "#(\"bob\" \"cat\" \"ann\" \"dan\" \"eve\")")]
    [InlineData("(.Substring :name 1)", "#(\"dan\" \"cat\" \"ann\" \"bob\" \"eve\")")]
    [InlineData("(desc (* :age -1))", "#(\"bob\" \"cat\" \"dan\" \"eve\" \"ann\")")]
    public void Sorting(string keys, string names) => Assert.Equal(names, Names($"(f/sort-by people {keys})"));

    [Fact]
    public void NotANumberGoesAfterTheNumbersAndBeforeWhatIsMissing() => Assert.Equal("#(1.0 2.0 ##NaN nil)",
        Eval("(f/column (f/sort-by (f/columns :x #(nil System.Double:NaN 2.0 1.0)) :x) :x)"));

    [Theory]
    [InlineData("(f/select people :age :name)", "#(:age :name)")]
    [InlineData("(f/select people \"name\")", "#(:name)")]
    [InlineData("(f/drop people :age :team)", "#(:name)")]
    [InlineData("(f/rename people :name :who \"age\" :years)", "#(:who :team :years)")]
    [InlineData("(f/rename people :name :age :age :name)", "#(:age :team :name)")]
    [InlineData("(f/with people :age 1 :new 2)", "#(:name :team :age :new)")]
    public void ChoosingColumns(string frame, string columns) => Assert.Equal(columns, Columns(frame));

    [Theory]
    [InlineData("(f/column (f/with people :a (+ :age 1) :b (* :a 2)) :b)", "#(62 nil 52 62 84)")]
    [InlineData("(f/column (f/fill-missing people :age 0 :team \"-\") :age)", "#(30 0 25 30 41)")]
    [InlineData("(f/column (f/fill-missing people :age 0 :team \"-\") :team)", "#(\"b\" \"a\" \"b\" \"a\" \"-\")")]
    [InlineData("(f/column (f/fill-missing people :age 0.5) :age)", "#(30.0 0.5 25.0 30.0 41.0)")]
    [InlineData("(f/shape (f/where people (> :age 99)))", "#(0 3)")]
    [InlineData("(f/cell (f/schema (f/where people (> :age 99))) 2 :type)", ":int")]
    [InlineData("(f/shape (f/sort-by (f/head people 0) :age))", "#(0 3)")]
    [InlineData("(f/column people :age)", "#(30 nil 25 30 41)")]
    [InlineData("(f/column (f/where (f/tail (f/head people 4) 3) (nil? :age)) :name)", "#(\"ann\")")]
    public void Changing(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(f/select people :nmae)", "there is no column :nmae")]
    [InlineData("(f/drop people :nmae)", "there is no column :nmae")]
    [InlineData("(f/select people :name :name)", "two columns are named :name")]
    [InlineData("(f/rename people :name)", "pairs")]
    [InlineData("(f/rename people :name :age)", "two columns would be named :age")]
    [InlineData("(f/head people -1)", "f/head")]
    [InlineData("(f/head people 1.5)", "f/head")]
    [InlineData("(f/where 1 (> :a 0))", "frame")]
    [InlineData("(f/sort-by people)", "sort-by")]
    [InlineData("(f/fill-missing people :age)", "pairs")]
    public void WhatIsWrongIsSaid(string source, string message) =>
        Assert.Contains(message, Assert.Throws<EvalException>(() => Run(source)).Diagnostic.Title
            + Assert.Throws<EvalException>(() => Run(source)).Message);
}
