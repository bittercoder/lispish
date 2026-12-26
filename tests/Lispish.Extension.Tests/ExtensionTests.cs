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

    private sealed class FailsToClose(string name, List<string> closed) : ILispishExtension, IDisposable
    {
        public string Name => name;

        public void Register(LispishRegistrar lispish)
        {
        }

        public void Dispose()
        {
            closed.Add(name);
            throw new IOException("it is stuck");
        }
    }

    [Fact]
    public void EveryExtensionIsDisposedOfTheLastAddedFirstThoughOneFails()
    {
        var closed = new List<string>();
        var evaluator = new Evaluator();
        evaluator.Use(new FailsToClose("first", closed));
        var second = evaluator.Use(new Greetings());
        evaluator.Use(new FailsToClose("third", closed));

        var error = Assert.Throws<AggregateException>(evaluator.Dispose);

        Assert.Equal(["third", "first"], closed);
        Assert.True(second.Disposed);
        Assert.Equal("the extension third failed as it was disposed of: it is stuck", error.InnerExceptions[0].Message);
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

    private sealed class Adds(string name, Action<LispishRegistrar> register) : ILispishExtension
    {
        public string Name => name;

        public void Register(LispishRegistrar lispish) => register(lispish);
    }

    private static string Refused(Action<LispishRegistrar> register, string name = "mine")
    {
        using var evaluator = new Evaluator();
        return Assert.Throws<InvalidOperationException>(() => evaluator.Use(new Adds(name, register))).Message;
    }

    private static void Function(LispishRegistrar lispish, string name) =>
        lispish.Function(name, _ => NilValue.Instance, "", "Does nothing.");

    [Fact]
    public void WhatIsRefusedBeforeAnAsyncFunctionWaitsUnderlinesTheArgument()
    {
        using var evaluator = With(out _);

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(define task (greet-later 5))"));

        Assert.Contains("this is an Integer", DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void WhatIsRefusedAfterItHasWaitedStillSaysWhatWasExpected()
    {
        using var evaluator = With(out _);

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(await (greet-eventually 5))"));

        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("a String", shown);
        Assert.Contains("Give the name in quotes", shown);
    }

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
        LispishRegistrar? kept = null;
        evaluator.Use(new Adds("mine", l => kept = l));

        var error = Assert.Throws<InvalidOperationException>(() => Function(kept!, "late"));

        Assert.Equal("the extension mine: it has registered already, and can add nothing more", error.Message);
    }

    [Fact]
    public void AnExtensionGivesLispishWhatDotNetGivesIt()
    {
        using var evaluator = new Evaluator();
        evaluator.Use(new Adds("mine", l => l.Function(
            "letters", _ => l.Host.ToLispish(new[] { "a", "b" }), "", "Gives two letters.")));

        Assert.Equal("\"a\"", evaluator.EvalAll("(first (letters))").ToSyntax());
    }

    [Fact]
    public void AnExtensionCanRequireTheDefaultLoadContext()
    {
        using var evaluator = new Evaluator { DefaultAssemblyLoadContext = AssemblyLoadContextKind.Collectible };

        evaluator.Use(new Adds("mine", l => l.RequireDefaultLoadContext()));

        Assert.Equal(AssemblyLoadContextKind.Default, evaluator.DefaultAssemblyLoadContext);
    }

    [Fact]
    public void AValueThatIsRefusedIsCutShortAndNotReadThrough()
    {
        using var evaluator = With(out _);
        var many = "(greet '(" + string.Join(' ', Enumerable.Range(0, 100_000)) + "))";

        var huge = Assert.Throws<EvalException>(() => evaluator.EvalAll(many));
        var endless = Assert.Throws<EvalException>(() => evaluator.EvalAll("(greet (range))"));

        Assert.StartsWith("greet: expected a String, got (0 1 2", huge.Message);
        Assert.True(huge.Message.Length < 500);
        Assert.StartsWith("greet: expected a String, got ", endless.Message);
    }

    [Fact]
    public void AnArgumentOfTheRightTypeCanBeRefusedForWhatItIs()
    {
        using var evaluator = new Evaluator();
        evaluator.Use(new Adds("mine", l => l.Function("wait", args => throw EvalException.BadValue(
            "wait", 0, args[0], "wait: the time has passed", "Too late", "this is in the past",
            "Give a time to come."), "until", "Waits.")));

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(wait 1999)"));

        Assert.StartsWith("wait: the time has passed", error.Message);
        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("Too late", shown);
        Assert.Contains("^^^^ this is in the past", shown);
        Assert.Contains("Give a time to come.", shown);
    }

    [Theory]
    [InlineData("(define (map x) x)")]
    [InlineData("(if true (define map 1))")]
    [InlineData("(do (defrecord map (x)))")]
    [InlineData("(defmacro mine-too () '(define map 1))\n(mine-too)")]
    public void HoweverSourceDefinesANameTheLanguageHasItIsRefused(string source)
    {
        using var evaluator = new Evaluator();

        var error = Assert.Throws<InvalidOperationException>(
            () => evaluator.Use(new Adds("mine", l => l.Source("mine.lsp", source))));

        Assert.Equal("the extension mine: map is defined already, so mine.lsp cannot define it", error.Message);
        Assert.Equal("(2)", evaluator.EvalAll("(map (lambda (x) (+ x 1)) '(1))").ToSyntax());
    }

    [Fact]
    public void SourceMayDefineItsOwnNameAgain()
    {
        using var evaluator = new Evaluator();

        evaluator.Use(new Adds("mine", l => l.Source("mine.lsp", "(define mine 1)\n(define mine 2)")));

        Assert.Equal("2", evaluator.EvalAll("mine").ToSyntax());
    }

    private sealed class Mendable() : Exception("it is broken"), IOffersFixes
    {
        public IEnumerable<Fix> FixesFor(SourcePosition at) => [new Fix("Mend it", [], Confidence.Likely)];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAsyncFunctionsFailureOffersItsFixesAsAnyFunctionsDoes(bool waits)
    {
        using var evaluator = new Evaluator();
        evaluator.Use(new Adds("mine", l => l.AsyncFunction("mend", async _ =>
        {
            if (waits) await Task.Delay(1);
            throw new Mendable();
        }, "", "Fails.")));

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(await (mend))"));

        Assert.IsType<Mendable>(error.InnerException);
        Assert.Equal("Mend it", Assert.Single(error.Diagnostic.Fixes).Title);
    }

    // Its name is read between the first look at whether the evaluator is disposed and the taking of the extension.
    private sealed class DisposesAsItIsNamed(Evaluator evaluator) : ILispishExtension
    {
        public string Name
        {
            get
            {
                evaluator.Dispose();
                return "late";
            }
        }

        public void Register(LispishRegistrar lispish) => Assert.Fail("it was registered");
    }

    [Fact]
    public void AnExtensionIsNotTakenByAnEvaluatorDisposedAsItWasBeingAdded()
    {
        var evaluator = new Evaluator();

        Assert.Throws<ObjectDisposedException>(() => evaluator.Use(new DisposesAsItIsNamed(evaluator)));
    }

    [Theory]
    [InlineData("(first (map greet-loudly '(\"\")))")]
    [InlineData("(apply greet-loudly '(\"\"))")]
    public void AValueRefusedWhereItsArgumentIsNotWrittenStillSaysWhatItWas(string source)
    {
        using var evaluator = With(out _);

        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));

        var shown = DiagnosticRenderer.Render(error);
        Assert.Contains("Empty name", shown);
        Assert.Contains("greet-loudly is given \"\": this name is empty", shown);
    }

    [Fact]
    public void AValueRefusedOfAHostsCallStillSaysWhatItWas()
    {
        using var evaluator = With(out _);

        var error = Assert.Throws<EvalException>(
            () => evaluator.Call(evaluator.LanguageValue("greet-loudly")!, new StringValue("")));

        Assert.Contains("greet-loudly is given \"\": this name is empty", DiagnosticRenderer.Render(error));
    }

    [Theory]
    [InlineData("url [headers...]")]
    [InlineData("url [header value]...")]
    [InlineData("url [[header]...]")]
    [InlineData("url & headers")]
    public void AParameterThatRepeatsTakesAnyNumberOfArguments(string signature)
    {
        using var evaluator = new Evaluator();
        evaluator.Use(new Adds("mine", l => l.Function("fetch", args => new IntValue(args.Count), signature, "Fetches.")));

        Assert.Equal("4", evaluator.EvalAll("(fetch 1 2 3 4)").ToSyntax());
        Assert.Throws<EvalException>(() => evaluator.EvalAll("(fetch)"));
    }

    [Theory]
    [InlineData("(set! map 1)", "map is defined already, so mine.lsp cannot change it")]
    [InlineData("(if true (set! map 1))", "map is defined already, so mine.lsp cannot change it")]
    [InlineData("(import System.Text.StringBuilder :as int)",
        "int names a type already, so mine.lsp cannot give the name to another")]
    public void SourceCannotReplaceWhatTheLanguageHas(string source, string refusal)
    {
        using var evaluator = new Evaluator();

        var error = Assert.Throws<InvalidOperationException>(
            () => evaluator.Use(new Adds("mine", l => l.Source("mine.lsp", source))));

        Assert.Equal($"the extension mine: {refusal}", error.Message);
        Assert.Equal("(2)", evaluator.EvalAll("(map (lambda (x) (+ x 1)) '(1))").ToSyntax());
    }

    [Theory]
    [InlineData("(import System.Text.StringBuilder :as Name)", "(import System.Text.Rune :as Name)",
        "Name names a type already, so other.lsp cannot give the name to another")]
    [InlineData("(require lispish.testing :as t)", "(require lispish.frames :as t)",
        "t stands for a module already, so other.lsp cannot give the name to another")]
    public void OneExtensionCannotTakeAnothersAlias(string first, string second, string refusal)
    {
        using var evaluator = new Evaluator();
        evaluator.Use(new Adds("mine", l => l.Source("mine.lsp", first)));
        evaluator.Use(new Adds("same", l => l.Source("same.lsp", first)));

        var error = Assert.Throws<InvalidOperationException>(
            () => evaluator.Use(new Adds("other", l => l.Source("other.lsp", second))));

        Assert.Equal($"the extension other: {refusal}", error.Message);
    }

    [Fact]
    public void SourceMayChangeWhatItDefined()
    {
        using var evaluator = new Evaluator();

        evaluator.Use(new Adds("mine", l => l.Source("mine.lsp", "(define mine 1)\n(set! mine 2)")));

        Assert.Equal("2", evaluator.EvalAll("mine").ToSyntax());
    }

    [Fact]
    public void AnAsyncFunctionThatGivesNoTaskIsSaidToHaveGivenNone()
    {
        using var evaluator = new Evaluator();
        evaluator.Use(new Adds("mine", l => l.AsyncFunction("none", _ => null!, "", "Gives nothing.")));

        var error = Assert.ThrowsAny<Exception>(() => evaluator.EvalAll("(none)"));

        Assert.Contains("the extension mine: none gave no task", error.Message);
    }
}
