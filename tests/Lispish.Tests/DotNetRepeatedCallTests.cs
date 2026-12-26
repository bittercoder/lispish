using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Lispish;

namespace Lispish.Tests;

// The same call site is run with one kind of argument and then another, so that nothing kept from the first call may
// decide what a later one means.
[Collection(RunsAloneCollection.Name)]
public class DotNetRepeatedCallTests
{
    private const string Calls = "Lispish.Tests.RepeatedCalls";

    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    // (f x) for each of the values, at the one site in f.
    private static string Each(string body, string values) => Eval($"""
        (define (f x) (try {body} (catch System.Exception e (.Detail e))))
        (map f (list {values}))
        """);

    [Theory]
    // One method, which is chosen without anything to compare it with.
    [InlineData("Int", "1 2 3000000000 4 \"a\" nil true 5", "int 1|int 2|!(3000000000)|int 4|!(\"a\")|!(nil)|!(true)|int 5")]
    [InlineData("Text", "\"a\" nil 1 \"b\"", "text a|text null|!(1)|text b")]
    [InlineData("Optional", "1 \"a\" 2", "1 7|!(\"a\")|2 7")]
    [InlineData("Rest", "1 \"a\" 2", "rest 1|!(\"a\")|rest 1")]
    [InlineData("Same", "1 \"a\" 2.5 true nil 1", "Int64 1|String a|Double 2.5|Boolean True|!(nil)|Int64 1")]
    // Several, chosen among by the arguments.
    [InlineData("Over", "1 \"a\" nil 3000000000 2.5 1b true 1",
        "long 1|string a|string null|long 3000000000|object 2.5|long 1|object true|long 1")]
    public void EachCallIsChosenForItsOwnArgument(string method, string values, string expected)
    {
        using var evaluator = new Evaluator();
        var results = (List)evaluator.EvalAll($"""
            (define (f x) (try ({Calls}:{method} x) (catch System.Exception e (.Detail e))))
            (apply list (map f (list {values})))
            """);

        // ! stands for the error that no method takes the arguments after it.
        Assert.Equal(expected.Replace("!", $"No {Calls}:{method} method takes ").Split('|'),
            results.Select(r => ((StringValue)r).Value));
    }

    [Theory]
    [InlineData("(Lispish.Tests.RepeatedCalls:Spread x)", "1 2", "(\"one 1\" \"one 2\")")]
    [InlineData("(Lispish.Tests.RepeatedCalls:Spread x x)", "1 2", "(\"many 2\" \"many 2\")")]
    [InlineData("(Lispish.Tests.RepeatedCalls:Spread)", "1 2", "(\"many 0\" \"many 0\")")]
    [InlineData("(Lispish.Tests.RepeatedCalls:Optional x 9)", "1 2", "(\"1 9\" \"2 9\")")]
    [InlineData("(System.String:Join \",\" x)", "(list 1 2) \"a\" (list 3)", "(\"1,2\" \"a\" \"3\")")]
    [InlineData("(System.Int32:TryParse x)", "\"1\" \"x\" \"2\"", "((true 1) (false 0) (true 2))")]
    public void ParamsOptionalAndOutParameters(string body, string values, string expected) =>
        Assert.Equal(expected, Each(body, values));

    [Fact]
    public void AnOutParameterOfAnInstanceMethodIsGivenBackEachTime() => Assert.Equal("((true 1) (false 0) (true 1))",
        Eval("""
            (define d (new System.Collections.Generic.Dictionary<string,int>))
            (.Add d "a" 1)
            (map (lambda (k) (.TryGetValue d k)) (list "a" "b" "a"))
            """));

    [Fact]
    public void OneNameOnReceiversOfDifferentTypes() => Assert.Equal("(\"1\" \"a\" \"True\" \"2\")", Eval("""
        (map (lambda (x) (.ToString x)) (list 1 "a" true 2))
        """));

    [Fact]
    public void ACastReceiverSeesOnlyTheMembersOfItsType() => Assert.Equal(
        "(true \"System.Collections.IList has no public instance member named Capacity\" true)", Eval("""
            (define a (new System.Collections.ArrayList))
            (list (try (= (.Capacity a) 0) (catch System.Exception e (.Detail e)))
                  (try (= (.Capacity (cast System.Collections.IList a)) 0) (catch System.Exception e (.Detail e)))
                  (try (= (.Capacity a) 0) (catch System.Exception e (.Detail e))))
            """));

    [Fact]
    public void AGenericMethodInfersItsTypeArgumentAtEachCall() =>
        Assert.Equal("(\"Int64\" \"String\" \"Double\" \"Int64\")",
            Each($"({Calls}:Kind x)", "1 \"a\" 2.5 2"));

    [Theory]
    [InlineData("Lispish.Tests.RepeatedCalls:Kind<System.Object>", "(\"Object\" \"Object\" \"Object\")")]
    [InlineData("Lispish.Tests.RepeatedCalls:Kind<System.String>",
        "(\"No Lispish.Tests.RepeatedCalls:Kind<System.String> method takes (1)\" \"String\" "
        + "\"No Lispish.Tests.RepeatedCalls:Kind<System.String> method takes (1)\")")]
    public void TheOnlyGenericMethodWithTypeArgumentsIsMatchedAtEachCall(string method, string expected) =>
        Assert.Equal(expected, Eval($"""
            (define (f x) (try ({method} x) (catch System.Exception e (.Detail e))))
            (list (f 1) (f "a") (f 1))
            """));

    [Fact]
    public void TypeArgumentsForAMethodThatIsNotThereAreAnErrorEachTime() => Assert.Equal(
        "(\"System.String has no public instance member named Nothing\" "
        + "\"System.String has no public instance member named Nothing\")", Eval("""
            (define (f) (try (.Nothing<System.Int32> "a") (catch System.Exception e (.Detail e))))
            (list (f) (f))
            """));

    [Fact]
    public void AnInstanceMethodThatIsTheOnlyOneRejectsEachBadArgument() =>
        Assert.Equal("(1 \"No .Add method takes (\\\"a\\\")\" 2 \"No .Add method takes (nil)\" 3)", Eval("""
            (define xs (new System.Collections.Generic.List<int>))
            (define (f x) (try (do (.Add xs x) (.Count xs)) (catch System.Exception e (.Detail e))))
            (map f (list 1 "a" 2 nil 3))
            """));

    [Fact]
    public void AMethodOfAProgramsOwnClassThatIsNotPublicIsNotReached() =>
        Assert.Equal("(1 \"Lispish.Tests.RepeatedCalls.Concealed has no public instance member named Secret\" 1)", Eval($"""
            (define (f x) (try (.Secret x) (catch System.Exception e (.Detail e))))
            (list (f (new {Calls.Replace("RepeatedCalls", "Visible")}))
                  (f ({Calls}:Hidden))
                  (f (new {Calls.Replace("RepeatedCalls", "Visible")})))
            """));

    [Fact]
    public void ManyThreadsOfOneEvaluatorEachGetTheirOwnChoice()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"""
            (define xs (new System.Collections.Generic.List<int>))
            (define (f x) (list ({Calls}:Over x) ({Calls}:Same x) ({Calls}:Kind x)))
            """);
        var calls = new[] { "(f 1)", "(f \"a\")", "(f 2.5)", "(f true)" }.Select(code => Parser.Parse(code)).ToArray();
        var expected = calls.Select(c => evaluator.Eval(c).ToSyntax()).ToArray();

        Parallel.For(0, 4000, i => Assert.Equal(expected[i % 4], evaluator.Eval(calls[i % 4]).ToSyntax()));
    }

    // The type and its only method may be unloaded, so calling it must not keep it.
    [Fact]
    public void CallingAMethodOfAnUnloadableTypeDoesNotKeepIt()
    {
        var type = CallAnUnloadableType();
        for (var i = 0; i < 10 && type.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(type.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CallAnUnloadableType()
    {
        var name = new AssemblyName("unloadable" + Guid.NewGuid().ToString("N"));
        var builder = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.RunAndCollect)
            .DefineDynamicModule(name.Name!)
            .DefineType($"Unloadable.{name.Name}", TypeAttributes.Public);
        var method = builder.DefineMethod("Twice", MethodAttributes.Public, typeof(long), [typeof(long)]);
        var code = method.GetILGenerator();
        code.Emit(OpCodes.Ldarg_1);
        code.Emit(OpCodes.Ldarg_1);
        code.Emit(OpCodes.Add);
        code.Emit(OpCodes.Ret);
        var type = builder.CreateType();

        using var evaluator = new Evaluator();
        Assert.Equal("(2 4)", evaluator.EvalAll($"""
            (define x (new {type.FullName}))
            (list (.Twice x 1) (.Twice x 2))
            """).ToSyntax());
        return new WeakReference(type);
    }
}

public static class RepeatedCalls
{
    public static string Int(int x) => $"int {x}";

    public static string Text(string? x) => $"text {x ?? "null"}";

    public static string Optional(int x, int y = 7) => $"{x} {y}";

    public static string Rest(params int[] x) => $"rest {x.Length}";

    public static string Same<T>(T x) where T : notnull => FormattableString.Invariant($"{typeof(T).Name} {x}");

    public static string Over(int x) => $"int {x}";

    public static string Over(long x) => $"long {x}";

    public static string Over(string? x) => $"string {x ?? "null"}";

    public static string Over(object x) =>
        FormattableString.Invariant($"object {(x is bool b ? b ? "true" : "false" : x)}");

    public static string Spread(int x) => $"one {x}";

    public static string Spread(params int[] x) => $"many {x.Length}";

    public static string Kind<T>(T x) => typeof(T).Name;

    public static object Hidden() => new Concealed();

    private sealed class Concealed
    {
        public int Other => 0;
    }
}

public sealed class Visible
{
    public int Secret() => 1;
}
