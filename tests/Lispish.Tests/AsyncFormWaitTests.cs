namespace Lispish.Tests;

// A wait in each position of if, define, and, or, let and try, which an async function runs through their classes.
public partial class AsyncTests
{
    // Throws once it has been suspended, so the error comes back to whatever waits for it.
    private const string Boom = """
        (defn-async boom [m] (await (A:Nothing)) (throw (new System.InvalidOperationException m)))

        """;

    [Theory]
    [InlineData("(if (await (later true)) 1 2)", "1")]
    [InlineData("(if (await (later false)) 1 2)", "2")]
    [InlineData("(if (await (later false)) 1)", "nil")]
    [InlineData("(if true (await (later 1)) (await (boom \"no\")))", "1")]
    [InlineData("(if false (await (boom \"no\")) (await (later 2)))", "2")]
    [InlineData("(def a (await (later 1))) a", "1")]
    [InlineData("(defn g [] 1) (await (later (g)))", "1")]
    [InlineData("(def add (fn-async [a] (+ a (await (later 1))))) (await (add 1))", "2")]
    [InlineData("(and (await (later true)) (await (later true)) (await (later true)))", "true")]
    [InlineData("(and (await (later true)) (await (later false)) (await (boom \"no\")))", "false")]
    [InlineData("(and (await (later true)) true)", "true")]
    [InlineData("(and true (await (later false)))", "false")]
    [InlineData("(or (await (later false)) (await (later true)) (await (boom \"no\")))", "true")]
    [InlineData("(or (await (later false)) (await (later false)))", "false")]
    [InlineData("(or false (await (later true)))", "true")]
    [InlineData("(let [a (await (later 1)) b (+ a 1) c (await (later (+ b 1)))] (list a b c))", "(1 2 3)")]
    [InlineData("(let [] (await (later 1)) (await (later 2)))", "2")]
    [InlineData("(def x 0) (let [] (def x (await (later 1))) x) x", "0")]
    [InlineData("(let [x (await (later 1))] (note \"a\") (note (await (later \"b\"))) x)", "1")]
    [InlineData("(let [g (fn-async [n] (if (= n 0) n (await (g (- n 1)))))] (await (g 3)))", "0")]
    [InlineData("(try (await (later 1)) (await (later 2)))", "2")]
    [InlineData("(try (finally (await (later 1))))", "nil")]
    [InlineData("(try (catch System.Exception e 1) (finally (await (later 1))))", "nil")]
    [InlineData("(try (await (boom \"a\")) (catch System.InvalidOperationException e))", "nil")]
    [InlineData("(try (note \"b\") (await (boom \"a\")) (note \"no\") (catch System.InvalidOperationException e "
        + "(note (await (later \"c\"))) (.Message e)) (finally (note (await (later \"f\")))))", "\"a\"")]
    [InlineData("(try (await (boom \"a\")) (catch System.FormatException e 1) "
        + "(catch (System.InvalidOperationException :Message \"a\") e :when (await (later true)) 2))", "2")]
    [InlineData("(try (try (await (boom \"a\")) (catch System.Exception e (await (boom \"b\"))) "
        + "(finally (note (await (later \"f\"))))) (catch System.Exception e (.Message e)))", "\"b\"")]
    [InlineData("(try (try (await (boom \"a\")) (catch System.Exception e :when (await (boom \"when\")) 1)) "
        + "(catch System.Exception e (.Message e)))", "\"when\"")]
    [InlineData("(try (try (await (boom \"a\")) (finally (await (boom \"last\")))) "
        + "(catch System.Exception e (.Message e)))", "\"last\"")]
    [InlineData("(try (try (await (boom \"a\")) (catch System.Exception e (throw e))) "
        + "(catch System.InvalidOperationException e (.Message e)))", "\"a\"")]
    public async Task Waits_InEveryPositionOfAForm(string body, string expected) =>
        Assert.Equal(expected, await Eval($"{Logging}{Boom}(defn-async f [] {body}) (f)"));

    // A catch whose pattern cannot be matched is an error of its own, and the finally is still run.
    [Theory]
    [InlineData("(catch (System.Exception :Nope 1) e 1)", "System.Exception has no property or field named Nope")]
    [InlineData("(catch (System.Exception 1 1) e 1)", "catch: expected a property such as :Message, got 1")]
    public async Task Try_RunsItsFinally_WhenMatchingACatchFails(string clause, string expected) =>
        Assert.StartsWith($"(\"f\" \"{expected}", await Eval(
            $"{Logging}{Boom}(defn-async f [] (try (try (await (boom \"a\")) {clause} (finally (note \"f\"))) "
            + $"(catch System.Exception e (note (.Message e)))) {Logged}) (f)"));

    [Theory]
    [InlineData("(if (await (boom \"x\")) 1)")]
    [InlineData("(if (await (later true)) (await (boom \"x\")))")]
    [InlineData("(def a (await (boom \"x\")))")]
    [InlineData("(and true (await (boom \"x\")) true)")]
    [InlineData("(or (await (boom \"x\")) 2)")]
    [InlineData("(let [a 1 b (await (boom \"x\"))] b)")]
    [InlineData("(let [a 1] (await (boom \"x\")) a)")]
    [InlineData("(try (await (boom \"x\")) (catch System.FormatException e 1))")]
    [InlineData("(try (await (boom \"x\")) (finally 1))")]
    public async Task AnErrorThrownWhileSuspended_IsPlacedWhereItWasThrown(string body)
    {
        var error = await Fails($"{Logging}{Boom}(defn-async f []\n  {body})\n(f)");
        Assert.Equal("x", error.Detail);
        Assert.Equal(5, error.Position.Line); // that of the throw, in boom
    }

    [Theory]
    [InlineData("(if (= n 0) :done (await (f (- n 1))))")]
    [InlineData("(if (await (A:Ready (= n 0))) :done (await (f (- n 1))))")]
    [InlineData("(and true (if (= n 0) :done (await (f (- n 1)))))")]
    [InlineData("(or false (if (= n 0) :done (await (f (- n 1)))))")]
    [InlineData("(let [m (await (A:Ready (- n 1)))] (if (< m 0) :done (await (f m))))")]
    [InlineData("(let [] (await (A:Ready 1)) (if (= n 0) :done (await (f (- n 1)))))")]
    public async Task AsyncTailCalls_ThroughEachForm_DoNotNest(string body) =>
        Assert.Equal(":done", await Eval($"(defn-async f [n] {body}) (f 50000)", maxDepth: 2));
}
