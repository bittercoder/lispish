using System.Runtime.CompilerServices;

namespace Lispish.Tests;

/// <summary>An evaluator that is no longer used can be collected, with everything it holds.</summary>
[Collection(RunsAloneCollection.Name)]
public class EvaluatorLeakTests
{
    [Theory]
    [InlineData("(+ 1 2)")]
    [InlineData("(def twice (fn [x] (* 2 x))) (when true (-> 3 twice inc))")]
    [InlineData("(map inc (filter even? (range 10)))")]
    public void ADiscardedEvaluatorIsFreed(string code) => AssertFreed(() => Discard(code, stop: false));

    [Fact]
    public void ADiscardedEvaluatorThatRanProcessesIsFreed() => AssertFreed(() => Discard(
        "(def p (spawn (fn-async [] (receive :go nil)))) (send p :go) (def q (spawn (fn-async [] (receive :never nil))))", stop: true));

    // What might be held for good by something that all evaluators share. A class from defclass that has methods is
    // not here: its type lasts as long as the process does, and its methods call the evaluator that defined it.
    [Theory]
    [InlineData("(System.Array:ConvertAll (.ToArray (System.Linq.Enumerable:Range 0 2)) (fn [x] x))")]
    [InlineData("(System.Array:ConvertAll (.ToArray (System.Linq.Enumerable:Range 0 2)) System.Math:Abs)")]
    [InlineData("(def o (reify (:implements System.IDisposable (Dispose [this] nil)))) (.Dispose o)")]
    [InlineData("(defunion shape (dot) (box side)) (match (box 1) (box s) s (dot) 0)")]
    [InlineData("(defn-async f [] (await (System.Threading.Tasks.Task:FromResult 1))) (.Result (f))")]
    [InlineData("(defexception Oops []) (try (raise-error \"no\") (catch System.Exception e 1))")]
    public void WhatAnEvaluatorUsedDoesNotKeepIt(string code) => AssertFreed(() => Discard(code, stop: false));

    [Fact]
    public void ADisposedEvaluatorThatDefinedAClassWithMethodsIsFreed() => AssertFreed(() => Discard(
        "(defclass Calc (static Add [(a int) (b int)] int (+ a b))) (Calc:Add 2 3)", dispose: true));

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
        held = EvaluatorDisposeTests.Holder.Keep(evaluator, "(fn [x] x)");
        evaluator.Dispose();
        return new WeakReference(evaluator);
    }

    [Fact]
    public void FormsThatOutliveTheirEvaluatorsDoNotKeepThem()
    {
        var forms = Parser.ParseAll("(def n 1) (when true (+ n 1))");
        AssertFreed(() => Discard(forms, stop: false));
        GC.KeepAlive(forms);
    }

    [Fact]
    public void CodeThatOutlivesAHostsFormDoesNotKeepItsEvaluator()
    {
        var forms = Parser.ParseAll("(defn-async f [] (keep 1) (await (System.Threading.Tasks.Task:FromResult 1)))");
        AssertFreed(() => Discard(forms, stop: false, setUp: DefineKeep));
        GC.KeepAlive(forms);
    }

    // The form's body holds its evaluator, as an extension's form does that keeps state.
    private static void DefineKeep(Evaluator evaluator) => evaluator.DefineForm(new NativeForm
    {
        Signature = "(keep text...)",
        Doc = "Gives nil.",
        Example = "(keep a)",
        Parts = [FormPart.Data("text...")],
        Run = (_, _) => Step.Value(evaluator.Eval(NilValue.Instance))
    });

    private static WeakReference Discard(string code, bool stop = false, bool dispose = false) =>
        Discard(Parser.ParseAll(code), stop, dispose);

    // Not inlined, so that nothing in the caller's frame keeps the evaluator alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Discard(
        IReadOnlyList<SExprBase> forms, bool stop, bool dispose = false, Action<Evaluator>? setUp = null)
    {
        var evaluator = new Evaluator();
        setUp?.Invoke(evaluator);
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
