namespace Lispish.Tests;

public sealed class Holder
{
    public static int Shared;
    // Test cases run at the same time, so each one that writes a static field has its own.
    public static int DottedShared;
    public int Number;
    public event EventHandler? Raised;
    public void Raise() => Raised?.Invoke(this, EventArgs.Empty);
    public static string Which(object value) => "object";
    public static string Which(string value) => "string";
    public System.Drawing.Point Where;
}

public partial class AsyncTests
{
    [Theory]
    [InlineData("(try (throw (await (later (new System.TimeoutException \"slow\")))) "
        + "(catch System.TimeoutException e (.Message e)))", "\"slow\"")]
    [InlineData("(.Message (new System.Exception (await (later \"made\"))))", "\"made\"")]
    [InlineData("(.Message (new System.ArgumentException (note \"1\") (await (later (note \"2\"))))) " + Logged, "(\"1\" \"2\")")]
    [InlineData("(.Count (new System.Collections.Generic.List<System.Object> (await (later '(a b)))))", "2")]
    [InlineData("(.Length (new System.Text.StringBuilder (cast System.String (await (later \"abc\")))))", "3")]
    [InlineData("(+ (cast System.Int32 (await (later 1))) 1)", "2")]
    [InlineData("(as System.String (await (later 1)))", "nil")]
    [InlineData("(Lispish.Tests.Holder:Which (cast System.Object (await (later \"s\"))))", "\"object\"")]
    [InlineData("(define h (new Lispish.Tests.Holder)) (set! (.Number h) (await (later 5))) (.Number h)", "5")]
    [InlineData("(set! Lispish.Tests.Holder:Shared (await (later 7))) Lispish.Tests.Holder:Shared", "7")]
    [InlineData("(System.Math.Max 3 (await (later 7)))", "7")]
    [InlineData("(let (s \"abc\") (s.Substring 1 (await (later 1))))", "\"b\"")]
    [InlineData("(let (s nil) (s?.Substring (await (later 1))))", "nil")]
    [InlineData("(set! Lispish.Tests.Holder.DottedShared (await (later 8))) Lispish.Tests.Holder.DottedShared", "8")]
    [InlineData("(define h (new Lispish.Tests.Holder)) (set! (.Number (await (later h))) 6) (.Number h)", "6")]
    [InlineData("(define h (new Lispish.Tests.Holder)) (add! (.Raised h) (await (A:Ready (lambda (s e) (note \"x\"))))) "
        + "(.Raise h) " + Logged, "(\"x\")")]
    [InlineData("(define h (new Lispish.Tests.Holder)) (define (on s e) (note \"x\")) "
        + "(add! (.Raised (await (A:Ready h))) on) (remove! (.Raised (await (A:Ready h))) on) (.Raise h) " + Logged, "()")]
    [InlineData("(case (await (later 2)) 1 :one 2 (await (later :two)))", ":two")]
    [InlineData("(unless false (when-let (x (await (later 1))) (->> x (+ (await (later 2))))))", "3")]
    public async Task Await_WorksInFormsThatEvaluateTheirArguments(string body, string expected) =>
        Assert.Equal(expected, await Eval($"{Logging}(define-async (f) {body}) (f)"));

    [Theory]
    [InlineData("(set! (.X (.Where h)) (await (later 1)))", ".X cannot be set on a copy of a struct")]
    [InlineData("(throw (await (later 1)))", "throw expects an exception, got 1")]
    [InlineData("(new (await (later 1)))", "new expects (new Type argument...)")]
    [InlineData("(set! 5 (await (later 1)))", "set! expects (set! place value)")]
    [InlineData("`(1 ,(await (later 1)))", "await is not supported inside quasiquote")]
    [InlineData("(reflect (await (later 1)))", "reflect expects (reflect type option...)")]
    public async Task Await_InFormsThatCannotTakeIt_SaysWhy(string body, string expected)
    {
        var error = await Fails($"{Logging}(define h (new Lispish.Tests.Holder)) (define-async (f) {body}) (f)");
        Assert.StartsWith(expected, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    // An option that the form does not have is refused before what follows it is evaluated.
    [Theory]
    [InlineData("(reflect System.String :limt (nope (await (later 1))))", "reflect: unknown option :limt")]
    [InlineData("(names :limt (nope (await (later 1))))", "names: unknown option :limt")]
    [InlineData("(namespaces System :limt (nope (await (later 1))))", "namespaces: unknown option :limt")]
    [InlineData("(types System.Text :limt (nope (await (later 1))))", "types: unknown option :limt")]
    [InlineData("(require \"x.lsp\" :refr (nope (await (later 1))))", "require expects")]
    [InlineData("(defclass C (:extends System.Object (:args (nope (await (later 1))))))", "defclass: ")]
    public async Task Await_AfterAMisspelledOption_IsNotEvaluated(string body, string expected) =>
        Assert.StartsWith(expected, (await Fails($"{Logging}(define-async (f) {body}) (f)")).Detail);

    // What is underlined is the await that cannot be waited for, not one that is data or is run later.
    [Theory]
    [InlineData("`(1 (await 2)\n,(await (later 3)))")]
    [InlineData("`(1 (await 2)\n,(await (my-identity (later 3))))")]
    [InlineData("(defclass C (M (this) (await 2))\n(:attributes (System.Obsolete (await (later \"x\")))))")]
    public async Task Await_Refused_IsTheOneUnderlined(string body)
    {
        var error = await Fails($"{Logging}(defmacro my-identity (x) x)\n(define-async (f)\n{body}) (f)");
        var first = $"{Logging}(defmacro my-identity (x) x)\n(define-async (f)\n".Count(c => c == '\n') + 2; // after the line that Eval puts first
        Assert.Contains($"line {first + 1}, column", DiagnosticRenderer.Render(error));
    }

    // The type is looked at before anything for its constructor is evaluated.
    [Theory]
    [InlineData("(reify (:extends System.String (:args (await (later (note \"made\"))))))")]
    [InlineData("(reify (:extends System.Exception (:args (await (later (note \"made\")))) (NoSuch (this) 1)))")]
    public async Task Await_ForAReifyThatCannotBeMade_IsNotEvaluated(string reify) =>
        Assert.Equal("()", await Eval(
            $"{Logging}(define-async (f) (try {reify} (catch System.Exception e nil)) " + Logged + ") (f)"));

    // A macro that fails is not remembered as expanded, so shows whether the methods are looked through each time.
    [Fact]
    public async Task Await_InAReifyMadeAgain_DoesNotLookThroughItsMethodsAgain() =>
        Assert.Equal("true", await Eval($"{Logging}" + """
            (define expansions 0)
            (defmacro broken () (set! expansions (+ expansions 1)) (throw (new System.Exception "broken")))
            (define-async (f)
              (reify (:extends System.Exception (:args (await (later "m"))) (ToString (this) (broken)))))
            (define-async (g)
              (await (f))
              (let (once expansions)
                (await (f))
                (await (f))
                (= once expansions)))
            (g)
            """));

    // A macro defined afterwards may change the answer, so it is asked again.
    [Fact]
    public async Task Await_RefusedOnceAMacroAddsIt_IsNoticed()
    {
        var error = await Fails($"{Logging}" + """
            (defmacro wait () 1)
            (define-async (f) (await (later 0)) `(,(wait)))
            (define (run) (f))
            (define before (await (run)))
            (defmacro wait () '(await (later 2)))
            (run)
            """);
        Assert.Equal("await is not supported inside quasiquote yet", error.Detail);
    }
}
