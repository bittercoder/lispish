namespace Lispish.Extension.Tests;

public class ExtensionTests
{
    private static Evaluator With(out Greetings greetings)
    {
        var evaluator = new Evaluator();
        greetings = evaluator.Use(new Greetings());
        return evaluator;
    }

    private static string Eval(string source)
    {
        using var evaluator = With(out _);
        return evaluator.EvalAll(source).ToSyntax();
    }

    [Theory]
    [InlineData("(greet \"Ada\")", "\"Hello, Ada\"")]
    [InlineData("(greet \"Ada\" \"Hi\")", "\"Hi, Ada\"")]
    [InlineData("(greet-all '(\"a\" \"b\"))", "(\"Hello, a\" \"Hello, b\")")]
    [InlineData("(greeting-of \"Ada\")", "\"Hello, Ada\"")]
    [InlineData("(def-twice width 21)\nwidth", "42")]
    [InlineData("(greet-with (lambda (s) s) 1)", "\"1\"")]
    [InlineData("(await (greet-later \"Ada\"))", "\"Hello, Ada\"")]
    [InlineData("(define-async (f) (await (greet-later \"Ada\")))\n(await (f))", "\"Hello, Ada\"")]
    public void WhatAnExtensionAddsIsPartOfTheLanguage(string source, string result) => Assert.Equal(result, Eval(source));

    [Fact]
    public void WhatAProgramDefinesDoesNotChangeWhatTheExtensionItselfCalls() =>
        Assert.Equal("(\"Hello, a\")", Eval("(define (greet x) x)\n(greet-all '(\"a\"))"));

    [Fact]
    public void EachEvaluatorHasItsOwnState()
    {
        using var one = With(out var first);
        using var other = With(out var second);

        one.EvalAll("(greet \"Ada\")");

        Assert.Equal((1, 0), (first.Greeted, second.Greeted));
        Assert.Same(first, one.Extension<Greetings>());
        Assert.Null(new Evaluator().Extension<Greetings>());
    }

    [Fact]
    public void AnExtensionIsDisposedWithItsEvaluator()
    {
        var evaluator = With(out var greetings);
        Assert.False(greetings.Disposed);

        evaluator.Dispose();

        Assert.True(greetings.Disposed);
        Assert.Throws<ObjectDisposedException>(() => evaluator.Use(new Greetings()));
    }

    [Fact]
    public void ASignatureIsWhatHelpAndArityGoBy()
    {
        using var evaluator = With(out _);
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(greet)"));

        Assert.Contains("(greet name [greeting])", DiagnosticRenderer.Render(error));
        var greet = Assert.IsType<BuiltinFunction>(evaluator.EvalAll("greet"));
        Assert.Equal(("name [greeting]", "Greets someone by name."), (greet.Signature, greet.Doc));
    }

    [Fact]
    public void AnArgumentTheExtensionRefusesIsShownAsOneOfTheLanguages()
    {
        using var evaluator = With(out _);
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(greet 5)"));

        Assert.Equal(
            """
            error: Type mismatch
              ┌─ input:1:8
              │
            1 │ (greet 5)
              │        ^ this is an Integer

            The greet function expects this argument to be of this type:

                a String

            But this argument has this value:

                5

            Give the name in quotes, as in (greet "Ada").
            """.ReplaceLineEndings("\n"),
            DiagnosticRenderer.Render(error).TrimEnd());
    }

    private sealed class Adds(string name, Action<ILispishRegistrar> register) : ILispishExtension
    {
        public string Name => name;

        public void Register(ILispishRegistrar lispish) => register(lispish);
    }

    private static string Refused(Action<ILispishRegistrar> register, string name = "mine")
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<InvalidOperationException>(() => evaluator.Use(new Adds(name, register))).Message;
    }

    private static void Function(ILispishRegistrar lispish, string name) =>
        lispish.Function(name, _ => NilValue.Instance, "", "Does nothing.");

    [Fact]
    public void WhatCannotBeAddedIsRefusedNamingTheExtension()
    {
        Assert.Equal("the extension mine: println is defined already, so give the function another name",
            Refused(l => Function(l, "println")));
        Assert.Equal("the extension mine: there is a form named if already, so give the function another name",
            Refused(l => Function(l, "if")));
        Assert.Equal("the extension mine: a b cannot be the name of a function, as it is not read as a plain name",
            Refused(l => Function(l, "a b")));
        Assert.Equal("the extension mine: there is a form named for-range already",
            Refused(l => { l.Form(ForRange.Form); l.Form(ForRange.Form); }));
        Assert.Equal("the extension mine: map is defined already, so greetings.lsp cannot define it",
            Refused(l => l.Source("greetings.lsp", "(define (map x) x)")));
        Assert.Equal("an extension's name is letters, digits, '-', '.' and '_', not \"my things\"",
            Refused(_ => { }, "my things"));
    }

    [Fact]
    public void SourceThatFailsSaysWhichExtensionAndWhere()
    {
        Assert.StartsWith("the extension mine: bad.lsp could not be loaded, at line 2, column 1: ",
            Refused(l => l.Source("bad.lsp", "(define x 1)\n(define y")));
        Assert.Equal("the extension mine: bad.lsp could not be loaded, in (define y (+ 1 nothing)): Unbound symbol: nothing",
            Refused(l => l.Source("bad.lsp", "(define y (+ 1 nothing))")));
    }

    [Fact]
    public void AnExtensionIsAddedOnceToAnEvaluator()
    {
        using var evaluator = With(out _);

        var error = Assert.Throws<InvalidOperationException>(() => evaluator.Use(new Greetings()));

        Assert.Equal("there is an extension named greetings already", error.Message);
    }

    [Fact]
    public void ARegistrarIsOnlyGoodWhileTheExtensionRegisters()
    {
        using var evaluator = new Evaluator();
        ILispishRegistrar? kept = null;
        evaluator.Use(new Adds("mine", l => kept = l));

        var error = Assert.Throws<InvalidOperationException>(() => Function(kept!, "late"));

        Assert.Equal("the extension mine: it has registered already, and can add nothing more", error.Message);
    }
}
