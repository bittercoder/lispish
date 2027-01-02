using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Lispish;
using KernelForm = Lispish.CoreEvalContext.KernelForm;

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
        Assert.Equal("3", Run(evaluator, "(let [x 2] (run (+ x 1)))"));
    }

    [Fact]
    public void ATailStepDoesNotNest()
    {
        using var evaluator = With("then", (context, form) => context.TailBody(form.Rest));
        Assert.Equal("done", Run(evaluator,
            "(defn f [n] (if (= n 0) 'done (then 1 (f (- n 1))))) (f 100000)"));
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
        Assert.Equal("14", Run(evaluator, "(def it 7) (+ (with-it 2 (+ it 5)) it)"));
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
            forms.With($"many-{i}", Mine()));
        Assert.Equal(Evaluator.CoreForms.Names.Count + 300, registry.Names.Count);
        Assert.NotNull(registry.Find("many-299"));
        Assert.Null(Evaluator.CoreForms.Find("many-299"));
    }

    [Fact]
    public void ARegistryTakesManyFormsAtOnce()
    {
        var mine = Mine();
        var registry = Evaluator.CoreForms.With(
            new Dictionary<string, Evaluator.SpecialForm> { ["one-of-mine"] = mine, ["two-of-mine"] = mine },
            new Dictionary<string, Evaluator.SpecialForm> { ["three-of-mine"] = mine });
        Assert.Equal(["one-of-mine", "two-of-mine", "three-of-mine"], registry.Names.TakeLast(3));
        Assert.Throws<ArgumentException>(() => Evaluator.CoreForms.With(
            new Dictionary<string, Evaluator.SpecialForm> { ["if"] = mine }));
    }

    [Fact]
    public void ANameCannotBeRegisteredTwice() => Assert.Throws<ArgumentException>(() =>
        Evaluator.CoreForms.With("if", Mine()));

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
        Assert.Equal("7", Run(evaluator, "(defn-async f [] (await (mine 1))) (.Result (f))"));
    }

    [Theory]
    [InlineData("(mine)")]
    [InlineData("(defn-async f [] (mine (await 1))) (.Result (f))")]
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
            CheckStatically = (_, form) => throw new EvalException("mine is not well written", form.Position)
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
    public void TheFormsAnEditorChecksSayHow(string name)
    {
        var form = Evaluator.CoreForms.Find(name)!;
        Assert.True(form.Check is not null || form.CheckStatically is not null);
    }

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
    [InlineData("(defn mine [x] x) (mine 1)", "1")]
    [InlineData("(let [mine (fn [x] x)] (mine 2))", "2")]
    [InlineData("(defmacro mine [x] x) (mine 3)", "3")]
    [InlineData("(defn mine [x] x) (lisp/mine 4)", "\"form\"")]
    public void AnAddedFormGivesWayToABinding(string source, string expected)
    {
        using var evaluator = WithForm("mine", Mine());
        Assert.Equal(expected, Run(evaluator, source));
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
    [InlineData("(defn mine [] 1)", "")]
    public void AnEditorIsToldNothingOfAProgramsOwnFunction(string run, string defined)
    {
        using var evaluator = WithForm("mine", Mine() with
        {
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

    [Fact]
    public void AFormWithNothingToRunItIsRefused()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Evaluator.CoreForms.With("mine", new Evaluator.SpecialForm("(mine x)", "A test's form.")));
        Assert.Equal("the special form mine has nothing to run it", error.Message);
    }

    // Only a KernelForm can reach the evaluator through a context, as the members that do are private to CoreEvalContext
    // and KernelForm is nested in it. The forms that could be an extension are not kernel forms.
    [Fact]
    public void TheDotNetAndLazyFormsAreNotKernelForms()
    {
        var others = BuiltInForms.All().Where(form => form is not KernelForm).Select(form => form.Name);
        Assert.Equal(
            ["reflect", "namespaces", "types", "values-of", "expect", "matches?", "explain", "fits?", "check", "infer", "unknowns", "language", "strict", "strict-check", "lazy-seq", "new", "add!", "remove!", "cast", "as", "typeof", "import"],
            others);
    }

    // They are written as an extension would be, outside the evaluator: of it they use only the descriptor types and what
    // any code may. Everything else they ask of a context.
    [Fact]
    public void TheDotNetAndLazyFormsReachTheEvaluatorOnlyThroughAContext()
    {
        var files = new[] { "DotNet", "Lazy" }
            .SelectMany(area => Directory.EnumerateFiles(Path.Combine(SourceFolder(), "Forms", area), "*.cs"));
        var source = string.Join("\n", files.Select(File.ReadAllText));
        var used = Regex.Matches(source, @"\bEvaluator\.(\w+)").Select(m => m.Groups[1].Value).Distinct().Order();
        Assert.Equal(["Arity", "CheckOptionNames", "IsTruthy", "Misshapen", "SpecialForm", "SplitOption"], used);
        Assert.DoesNotMatch(@"\bEnvironment\b", source);
    }

    // A form is added as it is, with nothing generated: one given only a context, and one that says what it waits for.
    private sealed class TwiceForm() : BuiltInForm("twice")
    {
        protected override Evaluator.SpecialForm Describe() =>
            new("(twice x)", "A test's form.") { Parts = [FormPart.Value("x")] };

        public override Step Evaluate(EvalContext context, List form) =>
            Step.Value(new List(context.Eval(form[1]), context.Eval(form[1])));
    }

    private sealed class LastForm() : WaitingForm("last-of")
    {
        protected override Evaluator.SpecialForm Describe() =>
            new("(last-of x y)", "A test's form.") { Parts = [FormPart.Code("x"), FormPart.Code("y")] };

        public override Step Evaluate(EvalContext context, List form)
        {
            context.Eval(form[1]);
            return context.Tail(form[2]);
        }

        public override Wait Begin(
            Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress) =>
            Wait.For(form[1], env);

        public override Wait Resume(
            Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress) =>
            Wait.Tail(form[2], env);
    }

    [Theory]
    [InlineData("(twice 1)", "(1 1)")]
    [InlineData("(defn-async f [] (twice (await (System.Threading.Tasks.Task:FromResult 2)))) (.Result (f))", "(2 2)")]
    [InlineData("(last-of 1 2)", "2")]
    [InlineData("(defn-async f [] (last-of (await (System.Threading.Tasks.Task:FromResult 1)) "
        + "(await (System.Threading.Tasks.Task:FromResult 3)))) (.Result (f))", "3")]
    public void AFormsClassIsAddedToARegistry(string source, string expected)
    {
        using var evaluator = new Evaluator(Core.Definitions, Evaluator.CoreForms.With(new TwiceForm(), new LastForm()));
        Assert.Equal(expected, Run(evaluator, source));
    }

    private static string SourceFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Lispish"));

    [Fact]
    public void TheRegistryListsTheFormsInTheOrderTheyWereGiven()
    {
        Assert.Equal(Evaluator.SpecialForms, Evaluator.CoreForms.Names);
        // The groups it is made of are put together in one order, which completions and listings show.
        const string order =
            "quote quasiquote unquote unquote-splicing def defn defn-async define declare defmacro macroexpand-1 macroexpand " +
            "macroexpand-all defrecord defexception defenum deftype declare-dotnet declare-dotnet-assembly defconstraint defconversion defmeta meta meta-of defclass definterface reify base raise-event " +
            "defgeneric defmethod defprotocol extend fn fn-async lambda async-lambda await reflect namespaces types values-of expect matches? explain fits? check infer unknowns language strict strict-check " +
            "names modules lazy-seq new mutable-dict mutable-set set! add! remove! cast as typeof " +
            "defunion-types try throw raise-error check-on-error using import require module needs if dosync " +
            "let cond and or do recur";
        Assert.Equal(order.Split(' '), Evaluator.CoreForms.Names);
    }

    [Fact]
    public void AskingAfterADeclaredShapeByPartOfATextAllocatesNothing()
    {
        var forms = Evaluator.CoreForms.Declaring("mine", Evaluator.CoreForms.Find("if")!);
        const string text = "lisp/mine other";
        Assert.True(forms.Declares(text.AsSpan(0, 9)));
        var before = GC.GetAllocatedBytesForCurrentThread();

        var found = forms.Declares(text.AsSpan(0, 9)) && !forms.Declares(text.AsSpan(10));

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(found);
    }
}
