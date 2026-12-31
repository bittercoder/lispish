using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check and running say of the patterns of a match.</summary>
public sealed class MatchCoverageTests
{
    private const string Types = """
        (defunion E (lit n) (add x y))
        (defunion U (c v) (d))
        (defunion AB (a v) (b))

        """;

    private static List<Finding> Found(string source) =>
        [.. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code is "incomplete-match" or "unreachable-clause" or "bad-form" or "strict")];

    private static string Fixed(string source, Finding finding)
    {
        foreach (var (start, end, with) in finding.Fixes[0].Edits.OrderByDescending(e => e.Start))
            source = source[..start] + with + source[end..];
        return source;
    }

    [Theory]
    [InlineData("(defn f [e] (match e (lit n) 1))", "add")]
    [InlineData("(defn f [e] (match e (lit n) 1 (add (lit x) (lit y)) 2))", "(add (lit _) (add _ _)) and (add (add _ _) _)")]
    [InlineData("(defn f [u] (match u (c (a _)) 1 (d) 2))", "(c (b))")]
    [InlineData("(defn f [t] (match t (a _) 1))", "b")]
    [InlineData("(defn f [p] (match p [(a x) & _] 1 [(b) & _] 2 [] 3))", null)]
    [InlineData("(defn f [x] (match x true 1 false 2))", null)]
    [InlineData("(defn f [x] (match x true 1))", null)]
    [InlineData("(defn f [x] (match x [a] 1))", null)]
    [InlineData("(defn f [x] (match x (list a) 1 (list a b) 2))", "(list) and (list _ _ _ & _)")]
    [InlineData("(defn f [t] (match t (a (? even?)) 1 (b) 2))", "a")]
    [InlineData("(defrecord point [x y])\n(defn f [p] (match p (point true y) 1))", null)]
    [InlineData("(defrecord point [x y])\n(defn f [p] (match p (point x (a _)) 1))", "(point _ (b))")]
    public void Run_and_check_agree(string source, string? missing)
    {
        var whole = Types + source;
        var found = Found(whole).Where(f => f.Severity == 1).ToList();
        using var evaluator = new Evaluator();
        // A function's match is judged when it first runs.
        var ran = Record.Exception(() => evaluator.EvalAll(whole + "\n(try (f nil) (catch NoMatchingClause e nil))"));
        if (missing is null)
        {
            Assert.Empty(found);
            Assert.Null(ran);
            return;
        }

        var expected = $"match: not exhaustive, missing {missing}";
        Assert.Equal(expected, Assert.Single(found).Whole!.Text);
        Assert.Equal(expected, Assert.IsType<EvalException>(ran).Detail);
        Assert.Empty(Found(Fixed(whole, found[0])));
    }

    [Theory]
    [InlineData("(defn f [t] (match t (a x) 1 (a y) 2 (b) 3))", "match: a is matched twice")]
    public void A_wrong_pattern_is_said_by_both(string source, string expected)
    {
        Assert.Equal(expected, Assert.Single(Found(Types + source)).Whole!.Text);
        using var evaluator = new Evaluator();
        Assert.Equal(expected, Assert.Throws<EvalException>(() => evaluator.EvalAll(Types + source + "\n(f (b))")).Detail);
    }

    [Theory]
    [InlineData("(defn f [t] (match t (a _) 1 (a true) 2 (b) 3))", "(a true)")]
    [InlineData("(defn f [t] (match t (a _) 1 (or (a true) (a false)) 2 (b) 3))", "(or (a true) (a false))")]
    [InlineData("(defn f [t] (match t 1 :a 1 :b _ :c))", "1")]
    public void A_clause_that_earlier_ones_cover_warns(string source, string clause)
    {
        var found = Assert.Single(Found(Types + source));
        Assert.Equal(2, found.Severity);
        Assert.Equal($"match: earlier clauses fit all that {clause} does", found.Whole!.Text);
    }

    [Theory]
    [InlineData("(defn f [(xs :type (List Integer))] :returns Integer (match xs (System.Collections.IEnumerable l) 1))")]
    [InlineData("(defunion S (a) (b))\n(defn f [(s :type a)] :returns Integer (match s (a) 1 (b) 2))")]
    [InlineData("(defunion Box<T> (box (v :type T)))\n(defn f [(x :type (or (Box Integer) (Box String)))] :returns Integer (match x (box (System.String s)) 1 (box v) 2))")]
    public void Strict_says_nothing_of_what_it_cannot_tell(string source) => Assert.Empty(Found("(strict)\n" + source));

    [Fact]
    public void Types_of_the_programs_own_are_not_taken_to_cover_each_other() => Assert.Empty(Found("""
        (defclass Vehicle (:closed))
        (defclass Car (:extends Vehicle))
        (defclass Bike (:extends Vehicle))
        (defn wheels [v] (match v (Car c) 4 (Bike b) 2))
        """));

    [Theory]
    [InlineData("(defn f [(u :type (or String nil))] :returns Integer (match u nil 1))", "String")]
    [InlineData("(defn f [(x :type (or String Int32))] :returns Integer (match x (System.String s) 1))", "Int32")]
    [InlineData("(defn f [(x :type System.DayOfWeek)] :returns Integer (match x :Monday 1 :Tuesday 2 :Wednesday 3 :Thursday 4 :Friday 5 :Saturday 6 :Sunday 7))", "a number with no name")]
    [InlineData("(defn f [(x :type (List Integer))] :returns Integer (match x [a] 1))", "(list) and (list _ _ & _)")]
    public void Strict_asks_for_what_the_declared_type_shows(string source, string missing)
    {
        Assert.Empty(Found(source));
        var strict = "(strict)\n" + source;
        var found = Assert.Single(Found(strict));
        Assert.Equal($"match: not exhaustive, missing {missing}", found.Whole!.Text);
        Assert.DoesNotContain(Found(Fixed(strict, found)), f => f.Whole!.Title == "Match does not cover every case");
    }

    [Theory]
    [InlineData("(defn f [(x :type (or String Int32))] :returns Integer (match x (System.String s) 1 (System.Uri u) 2 :else 3))", "(System.Uri u)")]
    public void Strict_warns_of_a_clause_that_the_type_rules_out(string source, string clause)
    {
        var found = Assert.Single(Found("(strict)\n" + source));
        Assert.Equal(2, found.Severity);
        Assert.Contains($"fits {clause}", found.Whole!.Text);
    }
}
