using System.Runtime.CompilerServices;

namespace Lispish.Tests;

/// <summary>An evaluator that is no longer used can be collected, with everything it holds.</summary>
[Collection(RunsAloneCollection.Name)]
public class EvaluatorLeakTests
{
    [Theory]
    [InlineData("(+ 1 2)")]
    [InlineData("(define twice (lambda (x) (* 2 x))) (when true (-> 3 twice inc))")]
    [InlineData("(map inc (filter even? (range 10)))")]
    public void ADiscardedEvaluatorIsFreed(string code) => AssertFreed(() => Discard(code, stop: false));

    [Fact]
    public void ADiscardedEvaluatorThatRanProcessesIsFreed() => AssertFreed(() => Discard(
        "(define p (spawn (async-lambda () (receive :go nil)))) (send p :go) (define q (spawn (async-lambda () (receive :never nil))))", stop: true));

    // What might be held for good by something that all evaluators share. A class from defclass that has methods is
    // not here: its type lasts as long as the process does, and its methods call the evaluator that defined it.
    [Theory]
    [InlineData("(System.Array:ConvertAll (.ToArray (System.Linq.Enumerable:Range 0 2)) (lambda (x) x))")]
    [InlineData("(System.Array:ConvertAll (.ToArray (System.Linq.Enumerable:Range 0 2)) System.Math:Abs)")]
    [InlineData("(define o (reify (:implements System.IDisposable (Dispose (this) nil)))) (.Dispose o)")]
    [InlineData("(defunion shape (dot) (box side)) (match (box 1) (box s) s (dot) 0)")]
    [InlineData("(define-async (f) (await (System.Threading.Tasks.Task:FromResult 1))) (.Result (f))")]
    [InlineData("(defexception Oops ()) (try (raise-error \"no\") (catch System.Exception e 1))")]
    public void WhatAnEvaluatorUsedDoesNotKeepIt(string code) => AssertFreed(() => Discard(code, stop: false));

    [Fact]
    public void ADisposedEvaluatorThatDefinedAClassWithMethodsIsFreed() => AssertFreed(() => Discard(
        "(defclass Calc (static Add ((a int) (b int)) int (+ a b))) (Calc:Add 2 3)", dispose: true));

    [Fact]
    public void ADisposedEvaluatorIsFreedThoughItsDelegateIsHeld()
    {
        Delegate? held = null;
        AssertFreed(() => DiscardKeeping(out held));
        GC.KeepAlive(held);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DiscardKeeping(out Delegate held)
    {
        var evaluator = new Evaluator();
        held = EvaluatorDisposeTests.Holder.Keep(evaluator, "(lambda (x) x)");
        evaluator.Dispose();
        return new WeakReference(evaluator);
    }

    [Fact]
    public void FormsThatOutliveTheirEvaluatorsDoNotKeepThem()
    {
        var forms = Parser.ParseAll("(define n 1) (when true (+ n 1))");
        AssertFreed(() => Discard(forms, stop: false));
        GC.KeepAlive(forms);
    }

    [Fact]
    public void CodeThatOutlivesAHostsFormDoesNotKeepItsEvaluator()
    {
        var forms = Parser.ParseAll("(define-async (f) (keep 1) (await (System.Threading.Tasks.Task:FromResult 1)))");
        AssertFreed(() => DiscardWithForm(forms));
        GC.KeepAlive(forms);
    }

    // The form's body holds its evaluator, as an extension's form does that keeps state.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DiscardWithForm(IReadOnlyList<SExprBase> forms)
    {
        var evaluator = new Evaluator();
        evaluator.DefineForm(new NativeForm
        {
            Signature = "(keep text...)",
            Doc = "Gives nil.",
            Example = "(keep a)",
            Parts = [FormPart.Data("text...")],
            Run = (_, _) => Step.Value(evaluator.Eval(NilValue.Instance))
        });
        foreach (var form in forms) evaluator.Eval(form);
        return new WeakReference(evaluator);
    }

    private static WeakReference Discard(string code, bool stop = false, bool dispose = false) =>
        Discard(Parser.ParseAll(code), stop, dispose);

    // Not inlined, so that nothing in the caller's frame keeps the evaluator alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Discard(IReadOnlyList<SExprBase> forms, bool stop, bool dispose = false)
    {
        var evaluator = new Evaluator();
        foreach (var form in forms) evaluator.Eval(form);
        if (stop) evaluator.StopProcesses();
        if (dispose) evaluator.Dispose();
        return new WeakReference(evaluator);
    }

    private static void AssertFreed(Func<WeakReference> make)
    {
        var made = Enumerable.Range(0, 2).Select(_ => make()).ToList();
        for (var i = 0; i < 4 && made.Any(r => r.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Thread.Sleep(20);
        }

        Assert.Equal(0, made.Count(r => r.IsAlive));
    }
}
