using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What a server's call clauses say they reply with, and the pid type that names a server.</summary>
[TestClass(DisableParallelization = true)]
public sealed class ServerReplyTypeTests
{
    private const string Counter = """
        (defserver counter
          (init [start] start)
          (call :get n :returns Integer (reply n n))
          (call (list :add k) n :returns Keyword (reply :ok (+ n k))))

        """;

    private static List<Finding> Errors(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", "(language :types :strict)\n" + source)
            .Where(f => f.Severity == 1)
    ];

    private static string Run(string source)
    {
        using var evaluator = new Evaluator();
        return evaluator.EvalAll(source).ToSyntax();
    }

    private static EvalException Fails(string source)
    {
        using var evaluator = new Evaluator();
        return Assert.ThrowsAny<EvalException>(() => evaluator.EvalAll(source));
    }

    [Theory]
    [InlineData("(defn-async f [] :returns Integer (+ 1 (await (call (spawn counter 10) :get))))")]
    [InlineData("(def c (spawn counter 10))\n(defn-async f [] :returns String (name (await (call c (list :add 5)))))")]
    [InlineData("(defn-async f [(c :type (Pid counter))] :returns Integer (+ 1 (await (call c :get))))")]
    [InlineData("(defn-async f [(c :type (Pid counter))] :returns Integer (let [t (call c :get)] (+ 1 (await t))))")]
    [InlineData("(defn-async f [(c :type (Pid counter))] :returns Integer (-> c (call :get) (await) (inc)))")]
    [InlineData("(defn f [(c :type (Pid counter))] :returns Pid c)")]
    [InlineData("(defn-async f [(c :type (Pid counter)) r] :returns (or Integer Keyword) (await (call c (expect Any r))))")]
    public void A_call_has_the_type_that_its_clause_replies_with(string source) => Assert.Empty(Errors(Counter + source));

    [Theory]
    [InlineData("(defn-async f [(c :type (Pid counter))] :returns Integer (+ 1 (await (call c (list :add 1)))))")]
    [InlineData("(defn-async f [(c :type (Pid counter)) r] :returns Boolean (await (call c (expect Any r))))")]
    [InlineData("(defn-async f [(c :type Pid)] :returns Integer (+ 1 (await (call c :get))))")]
    [InlineData("(defn f [(c :type (Pid counter))] :returns nil nil)\n(defn g [(c :type Pid)] :returns nil (f c))")]
    [InlineData("(defserver other (init [] 0))\n(defn f [(c :type (Pid counter))] :returns nil nil)\n(defn g [] :returns nil (f (spawn other)))")]
    public void A_reply_or_a_pid_that_does_not_fit_is_reported(string source) => Assert.Single(Errors(Counter + source));

    [Fact]
    public void A_reply_written_out_is_checked_against_the_clause() =>
        Assert.Single(Errors("(defserver s (init [] 0) (call :get n :returns Integer (reply \"five\" n)))"));

    [Fact]
    public void A_clause_that_says_nothing_asks_for_a_type_where_the_reply_is_used()
    {
        var found = Assert.Single(Errors("""
            (defserver s
              (init [] 0)
              (call :get n (reply :ok n)))
            (defn g [(k :type Keyword)] :returns nil nil)
            (defn-async f [(c :type (Pid s))] :returns nil (g (await (call c :get))))
            """));

        Assert.Contains(":returns", found.Hint);
        Assert.Contains(found.Fixes, fix => fix.Title == "Write :returns Keyword in the clause");
    }

    [Fact]
    public void A_clause_that_says_nothing_is_not_asked_for_a_type_that_nobody_needs() =>
        Assert.Empty(Errors("(defserver s (init [] 0) (call :get n (reply n n)))\n(defn-async f [(c :type (Pid s))] :returns nil (println (await (call c :get))))"));

    [Theory]
    [InlineData("(await (call (spawn counter 10) :get))", "10")]
    [InlineData("(await (call (spawn counter 10) (list :add 1)))", ":ok")]
    [InlineData("(matches? (Pid counter) (spawn counter 1))", "true")]
    [InlineData("(matches? (Pid counter) (spawn (fn-async [] nil)))", "false")]
    [InlineData("(def p (spawn (fn-async [] (await (counter 7)))))\n(await (call p :get))\n(matches? (Pid counter) p)", "true")]
    [InlineData("(defn f [(c :type (Pid counter))] c)\n(pid? (f (spawn counter 1)))", "true")]
    public void A_pid_knows_which_server_it_runs(string source, string expected) => Assert.Equal(expected, Run(Counter + source));

    [Fact]
    public void A_wrong_reply_stops_the_server_and_says_which_clause()
    {
        var error = Fails("""
            (defserver s (init [] 0) (call :get n :returns Integer (reply "five" n)))
            (await (call (spawn s) :get))
            """);

        Assert.Contains("s replies with Integer to :get, but the reply is ", error.Message);
    }

    [Fact]
    public void The_reply_of_a_stop_is_checked()
    {
        var error = Fails("""
            (defserver s (init [] 0) (call :get n :returns Integer (stop-server :normal :no n)))
            (await (call (spawn s) :get))
            """);

        Assert.Contains("but the reply is :no", error.Message);
    }

    [Theory]
    [InlineData("(defn f [(c :type (Pid counter))] c)\n(f (spawn (fn-async [] nil)))", "a pid of no server")]
    [InlineData("(defserver other (init [] 0))\n(expect (Pid counter) (spawn other))", "a (Pid other)")]
    [InlineData("(def old (spawn counter 1))\n(defserver counter (init [] 0))\n(expect (Pid counter) old)", "an earlier defserver counter")]
    public void A_pid_of_another_server_is_refused(string source, string said) =>
        Assert.Contains(said, DiagnosticRenderer.Render(Fails(Counter + source)));

    [Theory]
    [InlineData("(tell :a n :returns Integer (noreply n))")]
    [InlineData("(info :a n :returns Integer (noreply n))")]
    [InlineData("(terminate why n :returns Integer nil)")]
    [InlineData("(call :a n :returns Integer)")]
    [InlineData("(call :a n :when true :returns Integer (reply n n))")]
    [InlineData("(call :a :returns Integer n (reply n n))")]
    [InlineData("(call :a n :returns Integr (reply n n))")]
    public void Returns_is_only_for_a_call_clause_and_follows_the_state(string clause) =>
        Fails($"(defserver s (init [] 0) {clause})");
}
