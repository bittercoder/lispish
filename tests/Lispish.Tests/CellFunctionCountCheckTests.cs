using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>check reports a function given to swap! and the like that takes another number of arguments.</summary>
[LooseByDefault]
public sealed class CellFunctionCountCheckTests
{
    private const string Definitions = """
        (language :types :strict)
        (defn add [(a :type Integer) (b :type Integer)] :returns Integer (+ a b))
        (def total (atom 1))

        """;

    private static List<string> Found(string body) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Definitions + body)
            .Where(f => f.Severity <= 2).Select(f => f.Whole?.Text ?? f.Message)
    ];

    [Theory]
    [InlineData("(swap! total add)", "swap!: add takes 2 arguments, but is called with 1 argument")]
    [InlineData("(swap! total add 1 2)", "swap!: add takes 2 arguments, but is called with 3 arguments")]
    [InlineData("(swap! total (fn [a b] a))", "swap!: the fn takes 2 arguments, but is called with 1 argument")]
    [InlineData("(def t (tref 1))\n(dosync (commute! t add))", "commute!: add takes 2 arguments, but is called with 1 argument")]
    [InlineData("(send (agent 1) add)", "send: add takes 2 arguments, but is called with 1 argument")]
    [InlineData("(send-off (agent 1) add)", "send-off: add takes 2 arguments, but is called with 1 argument")]
    public void A_wrong_count_is_reported(string body, string said)
    {
        Assert.Equal(said, Assert.Single(Found(body)));
    }

    [Theory]
    [InlineData("(swap! total add 1)")]
    [InlineData("(swap! total (fn [a & more] a))")]
    [InlineData("(defn opt [(a :type Integer) &key (by 1)] :returns Integer a)\n(swap! total opt :by 2)")]
    [InlineData("(defn inbox [(p :type Pid)] (send p :hello))")]
    public void A_right_count_is_not(string body) => Assert.Empty(Found(body));
}
