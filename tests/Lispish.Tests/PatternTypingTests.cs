using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>The types of constructors and of the names that patterns bind.</summary>
public sealed class PatternTypingTests
{
    private const string Types = """
        (language :types :strict)
        (defunion Option<A> (some (v :type A)) (none))
        (defunion Tree<A> (leaf) (node (left :type (Tree A)) (v :type A) (right :type (Tree A))))
        (defn takes [(o :type (Option Int32))] :returns Integer 1)
        (defn text [(s :type String)] :returns Integer 1)

        """;

    private static List<string> Errors(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", Types + source)
            .Where(f => f.Severity == 1).Select(f => f.Message)];

    [Theory]
    [InlineData("(defn f [(t :type (Tree Int32))] :returns Integer (match t (node l v r) (+ v 1) (leaf) 0))")]
    [InlineData("(defn f [(o :type (Option Integer))] :returns Integer (match o (some v) (+ v 1) (none) 0))")]
    [InlineData("(defn f [] :returns Integer (takes (none)))")]
    [InlineData("(defn f [] :returns Integer (let [o (none)] (takes o)))")]
    [InlineData("(defn f [(c :type Boolean)] :returns Integer (takes (if c (some 1) (none))))")]
    [InlineData("(defn f [] :returns Integer (let [o (some 1)] (match o (some v) (+ v 1) (none) 0)))")]
    [InlineData("(defn f [] :returns Integer (match (node (leaf) 1 (leaf)) (node l v r) (+ v 1) (leaf) 0))")]
    public void Is_known(string source) => Assert.Empty(Errors(source));

    [Theory]
    [InlineData("(defn f [(t :type (Tree Int32))] :returns Integer (match t (node l v r) (text v) (leaf) 0))", "Int32")]
    [InlineData("(defn f [] :returns Integer (takes (some \"x\")))", "(some String)")]
    [InlineData("(defn f [] :returns Integer (let [o (some 1)] (match o (some v) v)))", "nothing here fits none")]
    [InlineData("(defn f [] :returns Integer (match (some 1) (some v) (text v) (none) 0))", "Integer")]
    public void Is_refused(string source, string said) => Assert.Contains(said, Assert.Single(Errors(source)));

    [Fact]
    public void A_bound_case_is_of_its_union()
    {
        var found = Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp",
            Types + "(defn f [] (let [o (some 1)] o))").Single(f => f.Whole?.Title == "Result not written");
        Assert.Contains(":returns (Option Integer)", found.Fixes[0].Title);
    }

    [Theory]
    [InlineData("(some (v :type A))", (int)1)]
    [InlineData("(call (f :type (fn [A] String)))", (int)2)]
    [InlineData("(both (f :type (fn [A] A)))", (int)3)]
    [InlineData("(cell (c :type (Array A)))", (int)3)]
    [InlineData("(more (next :type (List (T A)))) (end (v :type A))", (int)1)]
    public void Variance_follows_from_the_declaration(string cases, int expected)
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll($"(defunion T<A> {cases} (other))");
        Assert.Equal(expected, (int)evaluator.DeclarationNamed("T")!.VarianceOf(0));
    }
}
