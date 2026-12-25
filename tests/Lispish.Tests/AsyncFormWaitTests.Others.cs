namespace Lispish.Tests;

// A wait in each position of the other forms that an async function runs through their classes.
public partial class AsyncTests
{
    [Theory]
    [InlineData("(await (later 1))", "1")]
    [InlineData("(await (await (later (later 2))))", "2")]
    [InlineData("(define g (async-lambda (n) n)) (await (g (await (later 3))))", "3")]
    [InlineData("(define g (async-lambda (n) n)) (define (h) g) (await ((h) 4))", "4")]
    [InlineData("(cond (await (later false)) (await (boom \"no\")) (await (later true)) (await (later 2)))", "2")]
    [InlineData("(cond false 1 (await (later false)) 2)", "nil")]
    [InlineData("(cond (await (later false)) 1 :else 3)", "3")]
    [InlineData("(do (await (later 1)) (await (later 2)))", "2")]
    [InlineData("(define x 0) (do (define x (await (later 1))) x)", "1")]
    [InlineData("(using (a (await (later nil)) b nil) (await (later 1)) (await (later 2)))", "2")]
    [InlineData("(using (a (new System.IO.StringReader (await (later \"line\")))) (.ReadLine a))", "\"line\"")]
    [InlineData("(using (a (new System.IO.MemoryStream)) (await (later 1)))", "1")]
    [InlineData("(try (using (a (new System.IO.MemoryStream)) (await (boom \"u\"))) "
        + "(catch System.Exception e (.Message e)))", "\"u\"")]
    [InlineData("(try (using (a nil b (await (boom \"v\"))) 1) (catch System.Exception e (.Message e)))", "\"v\"")]
    [InlineData("(.Count (mutable-dict (\"a\" (await (later 1))) ((await (later \"b\")) 2)))", "2")]
    [InlineData("(.Count (mutable-set 1 (await (later 2)) (await (later 1))))", "2")]
    [InlineData("(.Count (mutable-set System.Int64 (await (later 2))))", "1")]
    [InlineData("(.Message (reify (:extends System.Exception (:args (await (later \"m\"))))))", "\"m\"")]
    [InlineData("(define-async (g n) (check-on-error n (> n 0) \"a positive number\" (+ n (await (later 1))))) "
        + "(await (g 1))", "2")]
    public async Task Waits_InEveryPositionOfTheOtherForms(string body, string expected) =>
        Assert.Equal(expected, await Eval($"{Logging}{Boom}(define-async (f) {body}) (f)"));

    [Fact]
    public async Task Waits_ForWhatRequireIsGiven()
    {
        var folder = Directory.CreateTempSubdirectory("lispish-wait").FullName;
        try
        {
            var path = Path.Combine(folder, "waited.lsp");
            File.WriteAllText(path, "(module waited (export one)) (define one 1)");
            var written = new StringValue(path).ToSyntax();
            Assert.Equal("1", await Eval(
                $"{Logging}(define-async (f) (require (await (later {written})) :as w) w/one) (f)"));
            Assert.Equal("1", await Eval(
                $"{Logging}(define-async (f) (require {written} :reload (await (later true)) :as w) w/one) (f)"));
        }
        finally
        {
            File.Delete(Path.Combine(folder, "waited.lsp"));
            Directory.Delete(folder);
        }
    }

    [Theory]
    [InlineData("(cond (await (boom \"x\")) 1)")]
    [InlineData("(cond true (await (boom \"x\")))")]
    [InlineData("(do (await (boom \"x\")) 1)")]
    [InlineData("(using (a nil) (await (boom \"x\")))")]
    [InlineData("(mutable-dict (1 (await (boom \"x\"))))")]
    [InlineData("(mutable-set (await (boom \"x\")))")]
    [InlineData("(reify (:extends System.Exception (:args (await (boom \"x\")))))")]
    public async Task AnErrorThrownWhileSuspended_IsPlacedWhereItWasThrown_InTheOtherForms(string body)
    {
        var error = await Fails($"{Logging}{Boom}(define-async (f)\n  {body})\n(f)");
        Assert.Equal("x", error.Detail);
        Assert.Equal(5, error.Position.Line);
    }

    [Theory]
    [InlineData("(cond (= n 0) :done :else (await (f (- n 1))))")]
    [InlineData("(do (await (A:Ready 1)) (if (= n 0) :done (await (f (- n 1)))))")]
    public async Task AsyncTailCalls_ThroughTheOtherForms_DoNotNest(string body) =>
        Assert.Equal(":done", await Eval($"(define-async (f n) {body}) (f 50000)", maxDepth: 2));
}
