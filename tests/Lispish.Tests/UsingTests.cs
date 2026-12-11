using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public sealed class Disposed(System.Collections.Generic.List<string> log, string name) : IDisposable
{
    public string Name => name;
    public void Dispose() => log.Add(name);
}

public class UsingTests
{
    private const string Setup =
        "(define log (new System.Collections.Generic.List<System.String>)) "
        + "(define (make n) (new Lispish.Tests.Disposed log n)) ";

    private const string Log = " (map (lambda (x) x) log)";

    [Theory]
    [InlineData("(using (a (make \"a\")) (.Name a))", "\"a\"")]
    [InlineData("(using (a (make \"a\") b (make \"b\")) 1)", "1")]
    [InlineData("(using (a nil) 2)", "2")]
    [InlineData("(using () 3)", "3")]
    public void Gives_the_body(string source, string expected) => Assert.Equal(expected, Eval(Setup + source));

    [Theory]
    [InlineData("(using (a (make \"a\") b (make \"b\")) 1)", "(\"b\" \"a\")")]
    [InlineData("(try (using (a (make \"a\")) (/ 1 0)) (catch System.Exception e 1))", "(\"a\")")]
    [InlineData("(try (using (a (make \"a\") b (/ 1 0)) 1) (catch System.Exception e 1))", "(\"a\")")]
    public void Disposes(string source, string expected) => Assert.Equal(expected, Eval(Setup + source + Log));

    [Theory]
    [InlineData("using expects (using (name value...) body...)", "(using a 1)")]
    [InlineData("using: a has no value", "(using (a) 1)")]
    [InlineData("using: 1 cannot be disposed", "(using (a 1) a)")]
    public void Errors(string message, string source) => Fails(message, source);
}

public class UsingHighlightTests
{
    [Fact]
    public void Bindings_are_not_highlighted_as_a_call() =>
        Assert.Equal(Highlighter.Render("(let (a 1) a)").Replace("let", "using"), Highlighter.Render("(using (a 1) a)"));
}
