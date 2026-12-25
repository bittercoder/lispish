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
}
