using System.Runtime.CompilerServices;
using Lispish;

namespace Lispish.Tests;

/// <summary>
/// A special form is a descriptor in the evaluator's registry, and one that runs itself is given an
/// <see cref="EvalContext"/>. The forms here are made by the tests, to see what a native form can do.
/// </summary>
public class FormRegistryTests
{
    private static Evaluator With(string name, FormEvaluation evaluate) => new(Core.Definitions,
        Evaluator.CoreForms.With(name, new Evaluator.SpecialForm($"({name} x...)", "A test's form.") { Evaluate = evaluate }));

    private static Evaluator WithForm(string name, Evaluator.SpecialForm form) =>
        new(Core.Definitions, Evaluator.CoreForms.With(name, form));

    private static Evaluator.SpecialForm Mine(FormEvaluation? evaluate = null) =>
        new("(mine x)", "A test's form.") { Evaluate = evaluate ?? ((_, _) => Step.Value(new StringValue("form"))) };

    private static string Run(Evaluator evaluator, string source) => evaluator.EvalAll(source).ToSyntax();

    [Fact]
    public void AFormIsGivenItsArgumentsAsWritten()
    {
        using var evaluator = With("as-written", (_, form) => Step.Value(form.Rest.First));
        Assert.Equal("(+ 1 2)", Run(evaluator, "(as-written (+ 1 2))"));
    }

    [Fact]
    public void AFormEvaluatesInTheScopeItIsWrittenIn()
    {
        using var evaluator = With("run", (context, form) => Step.Value(context.Eval(form.Rest.First)));
        Assert.Equal("3", Run(evaluator, "(let (x 2) (run (+ x 1)))"));
    }

    [Fact]
    public void ATailStepDoesNotNest()
    {
        using var evaluator = With("then", (context, form) => context.TailBody(form.Rest));
        Assert.Equal("done", Run(evaluator,
            "(define (f n) (if (= n 0) 'done (then 1 (f (- n 1))))) (f 100000)"));
    }

    [Fact]
    public void AChildScopeKeepsItsNamesToItself()
    {
        using var evaluator = With("with-it", (context, form) =>
        {
            var child = context.Child();
            child.Bind(new Symbol("it"), child.Eval(form.Rest.First));
            return child.Tail(form.Rest.Rest.First);
        });
        Assert.Equal("14", Run(evaluator, "(define it 7) (+ (with-it 2 (+ it 5)) it)"));
    }

    [Fact]
    public void AFormRaisesAnErrorAtItself()
    {
        using var evaluator = With("needs-one", (context, form) =>
            throw context.Misshapen("needs-one expects (needs-one x)", form));
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("\n  (needs-one)"));
        Assert.Equal((2, 3), (error.Position.Line, error.Position.Column));
        Assert.Equal("needs-one expects (needs-one x)", error.Detail);
    }

    [Fact]
    public void AFormBelongsToTheEvaluatorThatHasIt()
    {
        using var with = With("mine", (_, _) => Step.Value(NilValue.Instance));
        using var without = new Evaluator();
        Assert.Equal("nil", Run(with, "(mine)"));
        Assert.Throws<EvalException>(() => without.EvalAll("(mine)"));
    }

    // A symbol remembers which form it named, and code is run by more than one evaluator.
    [Fact]
    public void TheSameCodeIsReadByEachEvaluatorsOwnForms()
    {
        using var with = With("mine", (_, _) => Step.Value(NilValue.Instance));
        using var without = new Evaluator();
        var code = Parser.Parse("(mine)");
        var shared = Parser.Parse("(do 1)");

        Assert.Throws<EvalException>(() => without.Eval(code));
        Assert.Equal("nil", with.Eval(code).ToSyntax());
        Assert.Throws<EvalException>(() => without.Eval(code));
        Assert.Equal("1", without.Eval(shared).ToSyntax());
        Assert.Equal("1", with.Eval(shared).ToSyntax());
    }

    [Fact]
    public void AFormRegisteredAfterTheCodeHasRunIsStillFound()
    {
        using var without = new Evaluator();
        var code = Parser.Parse("(registered-later)");
        Assert.Throws<EvalException>(() => without.Eval(code));

        using var with = With("registered-later", (_, _) => Step.Value(NilValue.Instance));
        Assert.Equal("nil", with.Eval(code).ToSyntax());
        Assert.Throws<EvalException>(() => without.Eval(code));
    }

    [Fact]
    public void ARegistryHoldsAnyNumberOfForms()
    {
        var registry = Enumerable.Range(0, 300).Aggregate(Evaluator.CoreForms, (forms, i) =>
            forms.With($"many-{i}", new Evaluator.SpecialForm($"(many-{i})", "A test's form.")));
        Assert.Equal(Evaluator.CoreForms.Names.Count + 300, registry.Names.Count);
        Assert.NotNull(registry.Find("many-299"));
        Assert.Null(Evaluator.CoreForms.Find("many-299"));
    }

    [Fact]
    public void ARegistryTakesManyFormsAtOnce()
    {
        var mine = new Evaluator.SpecialForm("(mine)", "A test's form.");
        var registry = Evaluator.CoreForms.With(
            new Dictionary<string, Evaluator.SpecialForm> { ["one-of-mine"] = mine, ["two-of-mine"] = mine },
            new Dictionary<string, Evaluator.SpecialForm> { ["three-of-mine"] = mine });
        Assert.Equal(["one-of-mine", "two-of-mine", "three-of-mine"], registry.Names.TakeLast(3));
        Assert.Throws<ArgumentException>(() => Evaluator.CoreForms.With(
            new Dictionary<string, Evaluator.SpecialForm> { ["if"] = mine }));
    }

    [Fact]
    public void ANameCannotBeRegisteredTwice() => Assert.Throws<ArgumentException>(() =>
        Evaluator.CoreForms.With("if", new Evaluator.SpecialForm("(if)", "A test's form.")));

    [Theory]
    [InlineData("(names :special-form :match \"mine\")", "(#<special-form mine>)")]
    [InlineData("(doc-string 'mine)", "\"(mine x)\\nA test's form.\"")]
    public void AnAddedFormIsListedAsOne(string source, string expected)
    {
        using var evaluator = WithForm("mine", Mine());
        Assert.Equal(expected, Run(evaluator, source));
    }

    [Theory]
    [InlineData("mine", "mine is a special form")]
    [InlineData("(defmacro mine (x) x)", "defmacro: mine is a special form")]
    public void AnAddedFormsNameIsTreatedAsAForms(string source, string expected)
    {
        using var evaluator = WithForm("mine", Mine());
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        Assert.Contains(expected, DiagnosticRenderer.Render(error));
    }

    [Fact]
    public void AnAddedFormCanBeWhatATailAwaitIsGiven()
    {
        using var evaluator = WithForm("mine", Mine((_, _) =>
            Step.Value(Evaluator.FromDotNet(Task.FromResult(7L)))));
        Assert.Equal("7", Run(evaluator, "(define-async (f) (await (mine 1))) (.Result (f))"));
    }

    [Theory]
    [InlineData("(mine)")]
    [InlineData("(define-async (f) (mine (await 1))) (.Result (f))")]
    public void AFormsCheckIsMadeBeforeItIsRun(string source)
    {
        using var evaluator = WithForm("mine", Mine((_, _) => throw new InvalidOperationException("ran")) with
        {
            Check = (context, form) => throw context.Misshapen("mine is not to be run", form)
        });
        var error = Assert.ThrowsAny<Exception>(() => evaluator.EvalAll(source));
        Assert.Contains("mine is not to be run", error.ToString());
    }

    [Fact]
    public void AFormsStaticCheckIsWhatAnEditorIsToldAndIsNotMadeWhenItIsRun()
    {
        using var evaluator = WithForm("mine", Mine() with
        {
            CheckStatically = (form, _) => throw new EvalException("mine is not well written", form.Position)
        });
        Assert.Equal("mine is not well written", evaluator.ShapeError((List)Parser.Parse("(mine)"), [])?.Detail);
        Assert.Equal("\"form\"", Run(evaluator, "(mine)"));
    }

    [Theory]
    [InlineData("lazy-seq")]
    [InlineData("cond")]
    [InlineData("let")]
    [InlineData("lambda")]
    [InlineData("async-lambda")]
    [InlineData("define")]
    public void TheFormsAnEditorChecksSayHow(string name) =>
        Assert.NotNull(Evaluator.CoreForms.Find(name)?.CheckStatically);

    [Fact]
    public void AFormsCheckIsWhatAnEditorIsTold()
    {
        using var evaluator = WithForm("mine", Mine() with
        {
            Check = (context, form) => throw context.Misshapen("mine is not to be run", form)
        });
        var error = evaluator.ShapeError((List)Parser.Parse("(mine)"), []);
        Assert.Equal("mine is not to be run", error?.Detail);
    }

    [Theory]
    [InlineData("(mine 1)", "\"form\"")]
    [InlineData("(define (mine x) x) (mine 1)", "1")]
    [InlineData("(let (mine (lambda (x) x)) (mine 2))", "2")]
    public void AFormThatMayBeRedefinedGivesWayToABinding(string source, string expected)
    {
        using var evaluator = WithForm("mine", Mine() with { Redefinable = Redefinition.ByAnyBinding });
        Assert.Equal(expected, Run(evaluator, source));
    }

    [Fact]
    public void AFormThatMayNotBeRedefinedDoesNot()
    {
        using var evaluator = WithForm("mine", Mine());
        Assert.Equal("\"form\"", Run(evaluator, "(define (mine x) x) (mine 1)"));
    }

    [Theory]
    [InlineData("let", "ByModuleMacro")]
    [InlineData("cond", "ByModuleMacro")]
    [InlineData("defclass", "ByModuleMacro")]
    [InlineData("defmethod", "ByModuleMacro")]
    [InlineData("mutable-dict", "ByAnyBinding")]
    [InlineData("mutable-set", "ByAnyBinding")]
    public void TheFormsThatAProgramMayRedefine(string name, string redefinable)
    {
        Assert.Equal(redefinable, Evaluator.CoreForms.Find(name)!.Redefinable.ToString());
        Assert.Equal(6, Evaluator.CoreForms.Names.Count(n => Evaluator.CoreForms.Find(n)!.Redefinable != Redefinition.Never));
    }

    [Fact]
    public void AShapeErrorShowsHowAnAddedFormIsWritten()
    {
        using var evaluator = WithForm("mine", Mine((context, form) => throw context.Misshapen("mine expects (mine x)", form)));
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll("(mine)"));
        Assert.Contains("mine is written:\n\n    (mine x)\n", DiagnosticRenderer.Render(error) + "\n");
    }

    [Theory]
    [InlineData("", "mine")]
    [InlineData("(define (mine) 1)", "")]
    public void AnEditorIsToldNothingOfAProgramsOwnFunction(string run, string defined)
    {
        using var evaluator = WithForm("mine", Mine() with
        {
            Redefinable = Redefinition.ByAnyBinding,
            Check = (context, form) => throw context.Misshapen("mine is not to be run", form)
        });
        evaluator.EvalAll(run);
        Assert.Null(evaluator.ShapeError((List)Parser.Parse("(mine)"), defined.Split(' ')));
    }

    [Theory]
    [InlineData("(cond true)", "cond")]
    [InlineData("(let 1)", "let")]
    public void AnEditorIsToldNothingOfARedefinedFormOfTheLanguage(string source, string name)
    {
        using var evaluator = new Evaluator();
        var form = (List)Parser.Parse(source);
        Assert.NotNull(evaluator.ShapeError(form, []));
        Assert.Null(evaluator.ShapeError(form, [name]));
    }

    [Theory]
    [InlineData("if")]
    [InlineData("do")]
    [InlineData("and")]
    [InlineData("or")]
    [InlineData("lazy-seq")]
    [InlineData("quote")]
    [InlineData("quasiquote")]
    [InlineData("unquote")]
    [InlineData("unquote-splicing")]
    [InlineData("define")]
    [InlineData("lambda")]
    [InlineData("defmacro")]
    [InlineData("set!")]
    [InlineData("try")]
    [InlineData("throw")]
    [InlineData("await")]
    [InlineData("import")]
    [InlineData("require")]
    [InlineData("module")]
    [InlineData("needs")]
    public void TheControlAndKernelFormsRunFromTheRegistry(string name) =>
        Assert.NotNull(Evaluator.CoreForms.Find(name)?.Evaluate);

    [Fact]
    public void AFormWithNothingToRunItIsNotTakenForAFunction()
    {
        using var evaluator = WithForm("mine", new Evaluator.SpecialForm("(mine x)", "A test's form."));
        var error = Assert.Throws<InvalidOperationException>(() => evaluator.EvalAll("(define (mine x) x) (mine 1)"));
        Assert.Contains("the special form mine has nothing to run it", error.ToString());
    }

    // EvalContext's way to the evaluator is for the kernel: the forms that are never anyone's but the language's. A
    // form that could be an extension, as the .NET interop forms are to be, has only what a context gives.
    [Fact]
    public void OnlyTheKernelsDescriptorsReachTheEvaluatorThroughAContext()
    {
        string[] kernel =
        [
            "quote", "quasiquote", "unquote", "unquote-splicing", "module", "needs", "if", "do", "define", "set!",
            "lambda", "defmacro", "try", "throw", "await", "require", "import"
        ];
        var uses = Directory.EnumerateFiles(SourceFolder(), "*.cs", SearchOption.AllDirectories)
            .Where(f => Path.GetFileName(f) != "EvalContext.cs")
            .SelectMany(f => File.ReadLines(f).Select(line => (File: Path.GetFileName(f), Line: line.Trim())))
            .Where(u => u.Line.Contains("KernelEvaluator") || u.Line.Contains("KernelScope"))
            .ToList();

        Assert.NotEmpty(uses);
        Assert.DoesNotContain(uses, u => !kernel.Any(name => u.Line.StartsWith($"[\"{name}\"] = ", StringComparison.Ordinal)));
    }

    private static string SourceFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Lispish"));

    [Fact]
    public void TheRegistryListsTheFormsInTheOrderTheyWereGiven()
    {
        Assert.Equal(Evaluator.SpecialForms, Evaluator.CoreForms.Names);
        // The groups it is made of are put together in one order, which completions and listings show.
        const string order =
            "quote quasiquote unquote unquote-splicing define defmacro macroexpand-1 macroexpand " +
            "macroexpand-all defrecord defexception defclass definterface reify base raise-event " +
            "defgeneric defmethod defprotocol extend lambda async-lambda await reflect namespaces types " +
            "names modules lazy-seq new mutable-dict mutable-set set! add! remove! cast as typeof " +
            "defunion-types try throw raise-error check-on-error using import require module needs if " +
            "let cond and or do";
        Assert.Equal(order.Split(' '), Evaluator.CoreForms.Names);
    }
}
