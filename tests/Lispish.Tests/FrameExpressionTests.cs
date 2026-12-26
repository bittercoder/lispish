using Lispish;

namespace Lispish.Tests;

/// <summary>The column expressions that f/where, f/with and f/sort-by take.</summary>
public class FrameExpressionTests
{
    private const string Require = "(require lispish.frames :as f)\n";

    private const string Sales = """
        (define sales (f/columns
          :region #("north" "south" "north" nil)
          :units #(3 0 nil 8)
          :price #(2.5 4.0 1.0 nil)
          :day (list (new System.DateOnly 2026 1 2) (new System.DateOnly 2026 2 3) nil (new System.DateOnly 2027 3 4))))

        """;

    private static SExprBase Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(Require + Sales + source);
    }

    private static string Eval(string source) => Run(source).ToSyntax();

    private static EvalException Error(string source) => Assert.Throws<EvalException>(() => Run(source));

    // The values of a column made by an expression.
    private static string With(string expression) => Eval($"(f/column (f/with sales :x {expression}) :x)");

    private static string TypeOf(string expression) =>
        Eval($"(f/cell (f/schema (f/select (f/with sales :x {expression}) :x)) 0 :type)");

    [Theory]
    [InlineData("(+ :units 1)", "#(4 1 nil 9)", ":int")]
    [InlineData("(- :units)", "#(-3 0 nil -8)", ":int")]
    [InlineData("(* :units :price)", "#(7.5 0.0 nil nil)", ":double")]
    [InlineData("(+ :units 1 :units)", "#(7 1 nil 17)", ":int")]
    [InlineData("(- 10 :units 1)", "#(6 9 nil 1)", ":int")]
    [InlineData("(+ :price 0.5M)", "#(3.0 4.5 1.5 nil)", ":double")]
    [InlineData("(+ :units 0.5M)", "#(3.5M 0.5M nil 8.5M)", ":decimal")]
    [InlineData("(/ :units 2)", "#(1.5 0.0 nil 4.0)", ":double")]
    [InlineData("(/ :price 2)", "#(1.25 2.0 0.5 nil)", ":double")]
    [InlineData("(quot :units 2)", "#(1 0 nil 4)", ":int")]
    [InlineData("(mod :units 2)", "#(1 0 nil 0)", ":int")]
    [InlineData("(inc :units)", "#(4 1 nil 9)", ":int")]
    [InlineData("(abs (- :units))", "#(3 0 nil 8)", ":int")]
    [InlineData("(min :units 2)", "#(2 0 nil 2)", ":int")]
    [InlineData("(double :units)", "#(3.0 0.0 nil 8.0)", ":double")]
    public void Arithmetic(string expression, string values, string type)
    {
        Assert.Equal(values, With(expression));
        Assert.Equal(type, TypeOf(expression));
    }

    [Theory]
    [InlineData("(> :units 0)", "#(true false false true)")]
    [InlineData("(<= :units 3)", "#(true true false false)")]
    [InlineData("(< 0 :units 5)", "#(true false false false)")]
    [InlineData("(= :units 3)", "#(true false false false)")]
    [InlineData("(/= :units 3)", "#(false true false true)")]
    [InlineData("(!= :units 3)", "#(false true false true)")]
    [InlineData("(= :units nil)", "#(false false false false)")]
    [InlineData("(= :region \"north\")", "#(true false true false)")]
    [InlineData("(> :price :units)", "#(false true false false)")]
    [InlineData("(< :day (new System.DateOnly 2026 2 1))", "#(true false false false)")]
    [InlineData("(zero? :units)", "#(false true false false)")]
    [InlineData("(nil? :units)", "#(false false true false)")]
    [InlineData("(not (> :units 0))", "#(false true true false)")]
    public void Comparisons(string expression, string values) => Assert.Equal(values, With(expression));

    [Theory]
    [InlineData("(and (> :units 0) (= :region \"north\"))", "#(true false false false)")]
    [InlineData("(or (> :units 5) (nil? :region))", "#(false false false true)")]
    [InlineData("(and :region (.ToUpper :region))", "#(\"NORTH\" \"SOUTH\" \"NORTH\" nil)")]
    [InlineData("(or :region \"?\")", "#(\"north\" \"south\" \"north\" \"?\")")]
    [InlineData("(and (> :units 0) (/ 24 :units))", "#(8.0 false false 3.0)")]
    [InlineData("(if (> :units 0) (/ 24 :units) 0.0)", "#(8.0 0.0 0.0 3.0)")]
    [InlineData("(if (= :units 0) \"none\")", "#(nil \"none\" nil nil)")]
    [InlineData("(cond (nil? :units) \"?\" (> :units 5) \"many\" :else \"few\")", "#(\"few\" \"few\" \"?\" \"many\")")]
    [InlineData("(when (> :units 5) :units)", "#(nil nil nil 8)")]
    [InlineData("(-> :units (+ 1) (* 2))", "#(8 2 nil 18)")]
    [InlineData("(let (u (or :units 0) d (* u 2)) (+ d u))", "#(9 0 0 24)")]
    [InlineData("(case :region \"north\" \"N\" \"?\")", "#(\"N\" \"?\" \"N\" \"?\")")]
    [InlineData("(match :region \"south\" 1 _ 2)", "#(2 1 2 2)")]
    [InlineData("(if-let (r :region) (.ToUpper r) \"-\")", "#(\"NORTH\" \"SOUTH\" \"NORTH\" \"-\")")]
    [InlineData("(let [u (or :units 0) d (* u 2)] (+ d u))", "#(9 0 0 24)")]
    [InlineData("(let [r :region] (.ToUpper r))", "#(\"NORTH\" \"SOUTH\" \"NORTH\" nil)")]
    public void LogicAndControl(string expression, string values) => Assert.Equal(values, With(expression));

    [Theory]
    [InlineData("(.ToUpper :region)", "#(\"NORTH\" \"SOUTH\" \"NORTH\" nil)")]
    [InlineData("(.Contains :region \"or\")", "#(true false true nil)")]
    [InlineData("(.Length :region)", "#(5 5 5 nil)")]
    [InlineData("(str :region \"-\" :units)", "#(\"north-3\" \"south-0\" \"north-\" \"-8\")")]
    [InlineData("($ \"{:units,3}|\")", "#(\"  3|\" \"  0|\" \"   |\" \"  8|\")")]
    [InlineData("(.Year :day)", "#(2026 2026 nil 2027)")]
    [InlineData("(.DayNumber (.AddDays :day 1))", "#(739618 739650 nil 740044)")]
    [InlineData("(fstr :units \"=\" (:fmt \"N1\" (or :units 0)))", "#(\"3=3.0\" \"0=0.0\" \"=0.0\" \"8=8.0\")")]
    [InlineData("(System.Math:Max (cast System.Double :units) 1.0)", "#(3.0 1.0 nil 8.0)")]
    [InlineData("(System.Math:Sqrt :price)", "#(1.5811388300841898 2.0 1.0 nil)")]
    public void StringsAndDates(string expression, string values) => Assert.Equal(values, With(expression));

    [Theory]
    [InlineData("(define limit 2) (f/column (f/where sales (> :units limit)) :units)", "#(3 8)")]
    [InlineData("(define (big? n) (> (or n 0) 2)) (f/column (f/where sales (big? :units)) :units)", "#(3 8)")]
    [InlineData("(f/column (f/where sales (=> r (= (get r :region) \"south\"))) :units)", "#(0)")]
    [InlineData("(define (south? r) (= (get r :region) \"south\")) (f/column (f/where sales south?) :units)", "#(0)")]
    [InlineData("(f/column (f/with sales :x (=> r (count (keys r)))) :x)", "#(4 4 4 4)")]
    [InlineData("(define n 0) (define (next!) (set! n (+ n 1)) n) (f/column (f/with sales :x (next!)) :x)", "#(1 1 1 1)")]
    [InlineData("(define n 0) (define (tag u) (set! n (+ n 1)) n) (f/column (f/with sales :x (tag :units)) :x)", "#(1 2 3 4)")]
    [InlineData("(define tags {:region \"a\"}) (f/column (f/with sales :x (get tags (lit :region))) :x)", "#(\"a\" \"a\" \"a\" \"a\")")]
    [InlineData("(f/column (f/with sales :x (lit :open)) :x)", "#(:open :open :open :open)")]
    [InlineData("(f/column (f/with sales \"Unit Price\" :price :y (col \"Unit Price\")) :y)", "#(2.5 4.0 1.0 nil)")]
    [InlineData("(define which :units) (f/column (f/with sales :x (col which)) :x)", "#(3 0 nil 8)")]
    [InlineData("(define (twice x) (* x 2)) (f/column (f/with sales :x (map twice (list (or :units 0) 1))) :x)", "#((6 2) (0 2) (0 2) (16 2))")]
    [InlineData("(f/column (f/with sales :x (count (filter (=> c (= c #\\o)) (.ToCharArray (or :region \"\"))))) :x)", "#(1 1 1 0)")]
    [InlineData("(f/column (f/with sales :x (let (r (or :region \"\")) (count (filter (=> c (.Contains r (str c))) (list \"n\" \"o\"))))) :x)", "#(2 1 2 0)")]
    public void VariablesAndFunctions(string source, string expected) => Assert.Equal(expected, Eval(source));

    // What the program calls its own things does not matter to what a verb writes around them.
    [Theory]
    [InlineData("(define frame 2) (f/column (f/where sales (> :units frame)) :units)", "#(3 8)")]
    [InlineData("(define test 2) (define column 1) (f/column (f/where sales (> :units (+ test column))) :units)", "#(8)")]
    [InlineData("(define (+ a b) \"mine\") (f/column (f/with sales :x (+ :units 1)) :x)", "#(\"mine\" \"mine\" \"mine\" \"mine\")")]
    [InlineData("(let (> <) (f/column (f/where sales (> :units 2)) :units))", "#(0)")]
    [InlineData("(define (f/x) 1) (define (where a) a) (where (f/column (f/where sales (> :units 5)) :units))", "#(8)")]
    public void TheProgramsNamesMeanWhatItSays(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void AnIntColumnThatOverflowsGoesOnAsBigIntegers()
    {
        Assert.Equal("#(9223372036854775807 9223372036854775808N)",
            Eval("(f/column (f/with (f/columns :n #(9223372036854775806 9223372036854775807)) :x (inc :n)) :x)"));
        Assert.Equal("#(18446744073709551614N)",
            Eval("(f/column (f/with (f/columns :n #(9223372036854775807)) :x (+ :n :n)) :x)"));
    }

    [Theory]
    [InlineData("(f/with sales :x (+ :untis 1))", "there is no column :untis")]
    [InlineData("(f/where (f/head sales 0) (> :untis 1))", "there is no column :untis")]
    [InlineData("(f/with sales :x (/ :units 0))", "Division by zero")]
    [InlineData("(f/with sales :x (+ :region 1))", "not a number")]
    [InlineData("(f/where sales (< :region \"n\"))", "cannot compare")]
    [InlineData("(f/with sales :x (+ :price (decimal 1) (.ToUpper :region)))", "not a number")]
    [InlineData("(f/with sales :x (try :units))", "try cannot be used in a column expression")]
    [InlineData("(f/with sales :x (desc :units))", "desc")]
    [InlineData("(f/with sales :x)", "name")]
    [InlineData("(define n 1) (f/with sales :x (n :units))", "Not a function")]
    public void WhatIsWrongIsSaid(string source, string message) => Assert.Contains(message, Error(source).Message);

    // An error is shown at the part of the program's expression that raised it.
    [Theory]
    [InlineData("(f/with sales :x\n  (* 2\n     (/ :units 0)))", 3)]
    [InlineData("(f/where sales\n  (< :region \"n\"))", 2)]
    [InlineData("(define (bad x)\n  (first x))\n(f/with sales :x (bad :units))", 2)]
    public void AnErrorIsShownWhereItWasWritten(string source, int line)
    {
        var lines = (Require + Sales).Split('\n').Length - 1;
        Assert.Equal(lines + line, Error(source).Position.Line);
    }

    [Theory]
    [InlineData("(> :units minimum)", "units")]
    [InlineData("(and (> :a 1) (if :b (+ :c 1) (col \"d e\")))", "a,b,c,d e")]
    [InlineData("(let (x :a) (+ x (lit :no)))", "a")]
    [InlineData("(shout (.ToUpper :a) (str :b))", "a,b")]
    [InlineData("(count (filter (=> x (= x :not-a-column)) :tags))", "tags")]
    [InlineData("(+ 1 2)", "")]
    [InlineData("(=> r (get r :a))", null)]
    public void TheColumnsAnExpressionReadsAreKnown(string expression, string? columns)
    {
        using var evaluator = new Evaluator();
        var made = evaluator.EvalAll(Require + "(define minimum 1) (define (shout a b) a)\n"
            + $"(defmacro expression-of (x) (%frame-expression x))\n(expression-of {expression})");

        var read = evaluator.ColumnsRead((FrameExpression)made);

        Assert.Equal(columns, read is null ? null : string.Join(',', read.Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void AVerbCanBeAwaitedIn() => Assert.Equal("#(3 8)", Eval(
        "(define-async (big) (f/column (f/where sales (> :units (await (System.Threading.Tasks.Task:FromResult 2)))) :units))\n"
        + "(await (big))"));

    [Theory]
    [InlineData("1.5", ":double")]
    [InlineData("\"a\"", ":string")]
    [InlineData("(* :price 2)", ":double")]
    public void A_column_of_no_rows_keeps_the_type_that_the_expression_gives(string expression, string type) =>
        Assert.Equal(type, Eval($"(f/cell (f/schema (f/select (f/with (f/head sales 0) :x {expression}) :x)) 0 :type)"));
}
