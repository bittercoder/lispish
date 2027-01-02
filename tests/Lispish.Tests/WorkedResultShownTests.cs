using Lispish.LanguageServer;

namespace Lispish.Tests;

public class WorkedResultShownTests
{
    private const string Cost = "(defn order-cost [(cups :type Integer)] (* cups 3))\n";

    private readonly Evaluator _evaluator = new();


    [Theory]
    [InlineData(Cost + "(order-cost ", "Returns Integer.")]
    [InlineData(Cost + "(order-cost 2)\n(defn broken [x] (", "Returns Integer.")]
    [InlineData("(defn greet [x] (str \"hi \" x))\n(greet ", "Returns String.")]
    [InlineData("(defn pair<T> [(x :type T)] [x x])\n(pair ", "Returns (Vector T).")]
    [InlineData("(defn same<T> [(x :type T)] x)\n(same ", "Returns T.")]
    [InlineData("(defn down [(n :type Integer)] (if (= n 0) 0 (down (- n 1))))\n(down ", "Returns Integer.")]
    [InlineData("(defn down [(n :type Integer)] (cond (= n 0) \"done\" :else (down (- n 1))))\n(down ", "Returns String.")]
    [InlineData("(defn wrap [(n :type Integer)] (if (= n 0) 0 (list (wrap (- n 1)))))\n(wrap ", "Returns (or Integer (List Any)).")]
    [InlineData("(defn a [(n :type Integer)] (if (= n 0) \"x\" (b (- n 1))))\n(defn b [(n :type Integer)] (if (= n 0) 0 (a (- n 1))))\n(a ", "Returns (or String Integer).")]
    [InlineData("(defn a [(n :type Integer)] (cond (= n 0) \"x\" (= n 1) (a 0) :else (b n)))\n(defn b [(n :type Integer)] (if (= n 0) 0 (a (- n 1))))\n(b ", "Returns (or Integer String).")]
    [InlineData("(defn forever [x] (forever x))\n(forever ", "unknown until it runs")]
    [InlineData("(defn id [x] x)\n(id ", "unknown until it runs")]
    public void Signature_help_says_what_is_worked_out(string text, string expected)
    {
        var at = text.LastIndexOf(text.Contains("\n(defn broken") ? "2)" : " ", StringComparison.Ordinal);
        var cursor = text.Contains("\n(defn broken") ? at : text.Length;
        var line = new SignatureHelper(_evaluator).At(text, cursor)!;
        Assert.Contains(expected, line.Result);
    }

    [Fact]
    public void Help_says_what_a_definition_of_the_text_gives() => Assert.Contains("Returns Integer.",
        new Completer(_evaluator).Help("order-cost", Cost)!.Types);

    [Fact]
    public void Doc_says_what_a_session_function_gives()
    {
        _evaluator.EvalAll(Cost);
        Assert.Contains("Returns Integer.", new Completer(_evaluator).Documentation("order-cost"));
        Assert.Contains("Returns Integer.", _evaluator.EvalAll("(doc-string 'order-cost)").ToSyntax());
    }

    private const string Down = "(language :types :strict)\n(defn down [(n :type Integer)] (if (= n 0) 0 (down (- n 1))))\n";

    private static List<string> Found(string code) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Down + code)
            .Where(f => f.Severity <= 2).Select(f => f.Message)
    ];

    [Theory]
    [InlineData("(if (= n 0) 0 (f (- n 1)))")]
    [InlineData("(if-let [m (seq [n])] (f (- n 1)) 0)")]
    [InlineData("(cond (= n 0) 0 :else (f (- n 1)))")]
    [InlineData("(do (println n) (if (= n 0) 0 (f (- n 1))))")]
    [InlineData("(let [m (- n 1)] (if (= n 0) 0 (f m)))")]
    public void Each_form_that_can_end_in_the_call_is_worked_out(string body) =>
        Assert.Empty(Found($"(defn f [(n :type Integer)] {body})\n(defn twice [] (* 2 (f 3)))"));

    [Fact]
    public void Strict_mode_works_out_a_function_that_only_ends_in_itself() =>
        Assert.Empty(Found("(defn twice [(n :type Integer)] (* 2 (down n)))"));

    [Fact]
    public void A_wrong_use_of_what_it_gives_is_reported() => Assert.Contains("is an Integer",
        Assert.Single(Found("(defn text [(s :type String)] :returns String s)\n(text (down 2))")));
}
