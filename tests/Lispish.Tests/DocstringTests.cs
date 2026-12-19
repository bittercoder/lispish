using Lispish;

namespace Lispish.Tests;

public class DocstringTests
{
    private static Evaluator Run(string source)
    {
        var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(source)) evaluator.Eval(expression);
        return evaluator;
    }

    private static string Last(string source)
    {
        var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    [Fact]
    public void AFunction_KeepsALeadingStringAsItsDoc() =>
        Assert.Equal("Adds one.", Run("(define (inc x) \"Adds one.\" (+ x 1))").DocOf("inc"));

    [Fact]
    public void ADocstring_IsNotPartOfTheBody() => Assert.Equal("3", Last("(define (inc x) \"Adds one.\" (+ x 1)) (inc 2)"));

    [Fact]
    public void ALoneString_IsTheReturnValueNotADoc()
    {
        Assert.Equal("\"text\"", Last("(define (f) \"text\") (f)"));
        Assert.Null(Run("(define (f) \"text\")").DocOf("f"));
    }

    [Fact]
    public void AMacro_KeepsADoc()
    {
        var evaluator = Run("(defmacro twice (x) \"Runs x two times.\" (list 'do x x))");
        Assert.Equal("Runs x two times.", evaluator.DocOf("twice"));
        Assert.Equal("2", Last("(defmacro twice (x) \"Runs x two times.\" (list 'do x x)) (define n 0) (twice (set! n (+ n 1))) n"));
    }

    [Fact]
    public void ALambda_KeepsADoc() =>
        Assert.Equal("Adds one.", Run("(define inc (lambda (x) \"Adds one.\" (+ x 1)))").DocOf("inc"));

    [Fact]
    public void Describe_AndCompletion_UseTheDoc()
    {
        var evaluator = Run("(define (area r) \"The area of a circle.\\nMore.\" (* r r))");
        var found = new Completer(evaluator).Complete("(are", 4);
        Assert.Equal("(area r) - The area of a circle.", found.Detail(0));
    }

    [Fact]
    public void Doc_PrintsTheSignatureAndTheDoc() =>
        Assert.Equal("\"(inc x)\\nAdds one.\"", Last("(define (inc x) \"Adds one.\" (+ x 1)) (doc-string 'inc)"));

    [Fact]
    public void Doc_PrintsWhatDocStringGives()
    {
        var written = new StringWriter();
        var before = Console.Out;
        Console.SetOut(written);
        try { Last("(define (inc x) \"Adds one.\" (+ x 1)) (doc inc)"); }
        finally { Console.SetOut(before); }
        Assert.Equal("(inc x)\nAdds one.", written.ToString().TrimEnd().Replace("\r", ""));
    }

    [Fact]
    public void Doc_OfAnUndocumentedName_IsJustTheSignature() =>
        Assert.Equal("\"(f x)\"", Last("(define (f x) x) (doc-string 'f)"));
}
