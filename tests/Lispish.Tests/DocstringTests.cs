using Lispish;

namespace Lispish.Tests;

[TestClass(DisableParallelization = true)]
public class DocstringTests : IDisposable
{
    private readonly System.Collections.Generic.List<Evaluator> _made = [];

    public void Dispose()
    {
        foreach (var evaluator in _made) evaluator.Dispose();
    }

    private Evaluator Run(string source)
    {
        var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(source)) evaluator.Eval(expression);
        _made.Add(evaluator);
        return evaluator;
    }

    private static string Last(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Fact]
    public void AProtocolAndItsFunctionsMayHaveDocstrings() =>
        Assert.Equal("\"(area s)\\nEffect: pure.\\nThe area.\"", Last(
            "(defprotocol shape \"Things with a size.\" (area [s] \"The area.\")) (doc-string 'area)"));

    [Fact]
    public void AFunction_KeepsALeadingStringAsItsDoc() =>
        Assert.Equal("Adds one.", Run("(defn inc\n  \"Adds one.\"\n  [x] (+ x 1))").DocOf("inc"));

    [Fact]
    public void ADocstring_IsNotPartOfTheBody() => Assert.Equal("3", Last("(defn inc\n  \"Adds one.\"\n  [x] (+ x 1)) (inc 2)"));

    [Fact]
    public void ALoneString_IsTheReturnValueNotADoc()
    {
        Assert.Equal("\"text\"", Last("(defn f [] \"text\") (f)"));
        Assert.Null(Run("(defn f [] \"text\")").DocOf("f"));
    }

    [Fact]
    public void AMacro_KeepsADoc()
    {
        var evaluator = Run("(defmacro twice [x] \"Runs x two times.\" (list 'do x x))");
        Assert.Equal("Runs x two times.", evaluator.DocOf("twice"));
        Assert.Equal("2", Last("(defmacro twice [x] \"Runs x two times.\" (list 'do x x)) (def n 0) (twice (set! n (+ n 1))) n"));
    }

    [Fact]
    public void Doc_PrintsTheSignatureOfAMacro() => Assert.Equal(
        "\"(unless-zero n & body)\\nRuns the body.\"",
        Last("(defmacro unless-zero [n & body] \"Runs the body.\" (list 'if (list '= n 0) nil (cons 'do body))) (doc-string 'unless-zero)"));

    [Fact]
    public void ALambda_KeepsADoc() =>
        Assert.Equal("Adds one.", Run("(def inc (fn [x] \"Adds one.\" (+ x 1)))").DocOf("inc"));

    [Fact]
    public void Describe_AndCompletion_UseTheDoc()
    {
        var evaluator = Run("(defn area\n  \"The area of a circle.\\nMore.\"\n  [r] (* r r))");
        var found = new Completer(evaluator).Complete("(are", 4);
        Assert.Equal("(area r) - The area of a circle.", found.Detail(0));
    }

    [Fact]
    public void Doc_PrintsTheSignatureAndTheDoc() =>
        Assert.Equal("\"(inc x)\\nReturns Number.\\nEffect: pure.\\nAdds one.\"", Last("(defn inc\n  \"Adds one.\"\n  [x] (+ x 1)) (doc-string 'inc)"));

    [Fact]
    public void Doc_PrintsWhatDocStringGives()
    {
        var written = new StringWriter();
        var before = Console.Out;
        Console.SetOut(written);
        try { Last("(defn inc\n  \"Adds one.\"\n  [x] (+ x 1)) (doc inc)"); }
        finally { Console.SetOut(before); }
        Assert.Equal("(inc x)\nReturns Number.\nEffect: pure.\nAdds one.", written.ToString().TrimEnd().Replace("\r", ""));
    }

    [Fact]
    public void Doc_OfAnUndocumentedName_IsJustTheSignature() =>
        Assert.Equal("\"(f x)\\nEffect: pure.\"", Last("(defn f [x] x) (doc-string 'f)"));
}

public class SpecialFormTableTests
{
    [Fact]
    public void EverySpecialForm_HasASignatureThatNamesItAndADoc()
    {
        foreach (var name in Evaluator.SpecialForms)
        {
            var form = Evaluator.SpecialFormOf(name);
            Assert.NotNull(form);
            Assert.StartsWith("(" + name, form.Signature);
            Assert.False(string.IsNullOrWhiteSpace(form.Doc), name);
        }
    }

    [Fact]
    public void ADocOfASpecialForm_IsFound()
    {
        using var own = new Evaluator();
        Assert.StartsWith("Evaluates then if test is true", own.DocOf("if"));
    }

    [Fact]
    public void Doc_OfASpecialForm_SaysHowItIsWritten()
    {
        using var evaluator = new Evaluator();
        Assert.StartsWith("(if test then [else])\nEvaluates then", ((StringValue)evaluator.Eval(Parser.ParseAll("(doc-string 'if)").First())).Value);
    }
}

public class AsyncDocstringTests
{
    [Fact]
    public void AnAsyncFunction_KeepsADocAndShowsItsParameters()
    {
        using var evaluator = new Evaluator();
        foreach (var e in Parser.ParseAll("(defn-async fetch\n  \"Gets the page.\"\n  [url] url)")) evaluator.Eval(e);
        Assert.Equal("Gets the page.", evaluator.DocOf("fetch"));
        var found = new Completer(evaluator).Complete("(fet", 4);
        Assert.Equal("(fetch url) - Gets the page.", found.Detail(0));
    }
}
