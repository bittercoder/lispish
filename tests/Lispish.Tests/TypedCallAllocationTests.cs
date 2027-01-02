namespace Lispish.Tests;

public class TypedCallAllocationTests
{
    // (fib 12) makes 465 calls.
    private const int Calls = 465;

    private const string PlainFib = "(defn fib [n] (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))";

    private static long Extra(string declarations, string plain, string typed, string call)
    {
        long Of(string definition)
        {
            using var evaluator = new Evaluator();
            evaluator.EvalAll(declarations + definition);
            var parsed = Parser.Parse(call);
            return Allocations.Of(() => evaluator.Eval(parsed));
        }

        return Of(typed) - Of(plain);
    }

    [Fact]
    public void DeclaredParametersAllocateNothing()
    {
        var extra = Extra("", PlainFib, "(defn fib [(n :type Integer)] (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))",
            "(fib 12)");

        Assert.InRange(extra / Calls, 0, 8);
    }

    // What is left is the note that the result is still to be checked.
    [Fact]
    public void ADeclaredResultAllocatesOnlyWhatRemembersIt()
    {
        var extra = Extra("", PlainFib,
            "(defn fib [n] :returns Integer (if (< n 2) n (+ (fib (- n 1)) (fib (- n 2)))))", "(fib 12)");

        Assert.InRange(extra / Calls, 0, 64);
    }

    [Theory]
    [InlineData("(defunion shape (circle r) (dot))", "shape", "(circle 1)")]
    [InlineData("(defrecord item [n])", "item", "(item 1)")]
    [InlineData("(defunion Box<A> (empty) (full (v :type A)))", "(Box Int32)", "(full (cast Int32 1))")]
    [InlineData("", "(or Integer nil)", "1")]
    public void AParameterOfARecordOrUnionAllocatesNothing(string declaration, string type, string value)
    {
        var extra = Extra(declaration + "(def x " + value + ")", "(defn f [a] a)",
            "(defn f [(a :type " + type + ")] a)", "(f x)");

        Assert.Equal(0, extra);
    }

    // Nothing is made for a check that runs no test of the program's.
    [Theory]
    [InlineData("", "(List Integer)", "(list 1 2 3)")]
    [InlineData("", "(Vector Integer)", "[1 2 3]")]
    [InlineData("", "(Vector Int32)", "[(cast Int32 1) (cast Int32 2)]")]
    [InlineData("", "(Set Integer)", "(set [1 2])")]
    [InlineData("", "(Map Keyword Integer)", "{:a 1}")]
    [InlineData("", "{:name String :age Integer}", "{:name \"a\" :age 1}")]
    [InlineData("(deftype P {:name String})", "P", "{:name \"a\"}")]
    [InlineData("", "(Tuple Integer String)", "[1 \"a\"]")]
    [InlineData("", "(Integer :min 1 :max 9)", "5")]
    [InlineData("(defunion shape (circle r) (dot))", "(and shape Any)", "(circle 1)")]
    public void AParameterOfACompoundTypeAllocatesNothing(string declaration, string type, string value)
    {
        var extra = Extra(declaration + "(def x " + value + ")", "(defn f [a] a)",
            "(defn f [(a :type " + type + ")] a)", "(f x)");

        Assert.InRange(extra, long.MinValue, 0);
    }

    [Theory]
    [InlineData("Integer", "1")]
    [InlineData("String", "\"a\"")]
    [InlineData("(List Integer)", "(list 1 2 3)")]
    [InlineData("{:name String}", "{:name \"a\"}")]
    [InlineData("(Tuple Integer String)", "[1 \"a\"]")]
    [InlineData("(Integer :min 1)", "5")]
    [InlineData("(or Integer nil)", "5")]
    public void ExpectingATypeOfBuiltInNamesAllocatesNothing(string type, string value)
    {
        var extra = Extra("(def x " + value + ")", "(defn f [] (do x))", "(defn f [] (expect " + type + " x))", "(f)");

        Assert.InRange(extra, long.MinValue, 0);
    }

    [Fact]
    public void AUnionThatWasRequiredIsAskedWithoutRunningItsTest()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(folder, "shapes.lsp"), "(module shapes (export shape shape? circle))\n(defunion shape (circle r) (dot))");
        var require = "(require \"" + Path.Combine(folder, "shapes.lsp").Replace("\\", "/") + "\" :refer (shape circle))";

        var extra = Extra(require + "(def x (circle 1))", "(defn f [a] a)", "(defn f [(a :type shape)] a)", "(f x)");

        Assert.Equal(0, extra);
    }
}

// Checks that are answered without running anything.
public class CheapTypeCheckTests
{
    [Theory]
    [InlineData("(defunion a (x) (y)) (defunion b (z) (w)) (defn f [(v :type a)] v) (f (z))")]
    [InlineData("(defunion a (x) (y)) (defn f [(v :type a)] v) (defunion a (x) (y) (z)) (f (z))")]
    [InlineData("(defunion a (x) (y)) (defn a? [v] false) (defn f [(v :type a)] v) (f (x))")]
    [InlineData("(defunion a (x) (y)) (def c (x)) (defn x? [v] false) (defn f [(v :type a)] v) (f c)")]
    [InlineData("(expect (match-arg x :a Integer) 1)")]
    [InlineData("(require lispish.frames :as f) (defrecord sale [(units :type (where Integer even? \"even\"))]) (defn g [(a :type (Frame sale))] a) (g (f/columns :units [3]))")]
    [InlineData("(defrecord String [n]) (expect String \"a\")")]
    [InlineData("(expect Integer \"a\")")]
    [InlineData("(defn f [x] (expect (List Integer) x)) (f (list 1)) (defrecord Integer [n]) (f (list 2))")]
    [InlineData("(defn f [x] (expect {:n Integer} x)) (f {:n 1}) (deftype Integer String) (f {:n 2})")]
    public void AValueOfAnotherTypeIsRefused(string code)
    {
        using var evaluator = new Evaluator();

        Assert.Throws<EvalException>(() => evaluator.EvalAll(code));
    }

    [Fact]
    public void ARecordNamedAsABuiltInTypeIsWhatExpectAsksFor()
    {
        using var evaluator = new Evaluator();

        evaluator.EvalAll("(defrecord String [n]) (expect String (String 1))");
    }
}
