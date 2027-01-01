using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What check and running say of the patterns of a match.</summary>
[LooseByDefault]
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
    [InlineData("(defn f [t] (match t (a _) 1 (b) 2 nil 3))", null)]
    [InlineData("(defn f [t] (match t (a _) 1 nil 3))", "b")]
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
    [InlineData("(defn f [(x :type (or AB nil))] :returns Any (match x (a v) v (b) 2))", "nil")]
    [InlineData("(defn f [(x :type (or AB nil))] :returns Any (match x (a v) v))", "b and nil")]
    [InlineData("(defn f [(x :type (or AB String))] :returns Any (match x (a v) v (b) 2))", "String")]
    public void Strict_asks_for_what_a_declared_union_is_one_choice_with(string source, string missing)
    {
        var strict = "(language :types :strict)\n" + Types + source;
        var found = Assert.Single(Found(strict), f => f.Severity == 1);
        Assert.Equal($"match: not exhaustive, missing {missing}", found.Whole!.Text);
        if (missing == "String") Assert.Empty(found.Fixes);
        else Assert.DoesNotContain(Found(Fixed(strict, found)), f => f.Severity == 1 && f.Code != "strict");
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
    [InlineData("(defunion Box<T> (box (v :type T)))\n(defn f [(x :type (or (Box Integer) (Box String)))] :returns Integer (match x (box (System.String s)) 1 (box v) 2))")]
    public void Strict_says_nothing_of_what_it_cannot_tell(string source) => Assert.Empty(Found("(language :types :strict)\n" + source));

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
        var strict = "(language :types :strict)\n" + source;
        var found = Assert.Single(Found(strict));
        Assert.Equal($"match: not exhaustive, missing {missing}", found.Whole!.Text);
        Assert.DoesNotContain(Found(Fixed(strict, found)), f => f.Whole!.Title == "Match does not cover every case");
    }

    [Theory]
    [InlineData("(defn f [(x :type (or String Int32))] :returns Integer (match x (System.String s) 1 (System.Uri u) 2 :else 3))", "(System.Uri u)")]
    public void Strict_warns_of_a_clause_that_the_type_rules_out(string source, string clause)
    {
        var found = Assert.Single(Found("(language :types :strict)\n" + source));
        Assert.Equal(2, found.Severity);
        Assert.Contains($"fits {clause}", found.Whole!.Text);
    }

    private const string Uncovered = "Match does not cover every case";

    // Each type name that the suggested clause can have, with a value of it.
    [Theory]
    [InlineData("", "String", "\"a\"")]
    [InlineData("", "Integer", "10N")]
    [InlineData("", "Int64", "1")]
    [InlineData("", "Number", "1.5")]
    [InlineData("", "Ratio", "1/2")]
    [InlineData("", "Keyword", ":a")]
    [InlineData("", "Map", "{:a 1}")]
    [InlineData("", "Set", "#{1}")]
    [InlineData("", "Seq", "[1]")]
    [InlineData("", "Function", "inc")]
    [InlineData("", "Atom", "(atom 1)")]
    [InlineData("", "System.Guid", "(System.Guid:NewGuid)")]
    [InlineData("", "nil", "nil")]
    [InlineData("", "(one-of :x :y)", ":x")]
    [InlineData("(deftype P {:a Integer})", "P", "{:a 1}")]
    [InlineData("(deftype Id Integer)", "Id", "3")]
    [InlineData("(defprotocol Sh (sh [x]))\n(extend int Sh (sh [x] 1))", "Sh", "1")]
    public void The_suggested_clause_runs(string setup, string type, string value)
    {
        var other = type == "String" ? "Boolean System.Boolean" : "String System.String";
        var source = $"(language :types :strict)\n{setup}\n(defn f [(x :type (or {other.Split(' ')[0]} {type}))] "
            + $"(match x ({other.Split(' ')[1]} s) s))";
        var found = Assert.Single(Found(source), f => f.Whole!.Title == Uncovered);

        var whole = Fixed(source, found);

        Assert.DoesNotContain(Found(whole), f => f.Whole!.Title is Uncovered or "Bad form" or "Unknown type");
        using var evaluator = new Evaluator();
        evaluator.EvalAll(whole + $"\n(f {value})");
    }

    // A shape is no head of a pattern, so no clause is offered for one.
    [Fact]
    public void No_clause_is_offered_for_a_type_that_cannot_head_a_pattern()
    {
        var found = Assert.Single(Found(
            "(language :types :strict)\n(defn f [(x :type (or String {:a Integer}))] (match x (System.String s) s))"), f => f.Whole!.Title == Uncovered);

        Assert.Empty(found.Fixes);
    }

    [Theory]
    [InlineData("(match 10N (Integer n) (+ n 1))", "11")]
    [InlineData("(match \"a\" (String s :Length n) n)", "1")]
    [InlineData("(match 5 (String s) 1 :else 2)", "2")]
    [InlineData("(match 2 (Double _) 1 (BigInteger _) 2 (Int32 _) 3 (Int64 _) 4)", "4")]
#if NET11_0_OR_GREATER
    [InlineData("(deftype N (or Integer String)) (defunion V long string) (match (new V 5) (N n) n)", "5")]
    [InlineData("(defunion V long string) (match (new V 5) (Integer n) n (String s) 0)", "5")]
    [InlineData("(defunion V long string) (try (match (new V 5) (String s) 0) (catch System.Exception e (.Contains (.Message e) \"missing Int64\")))",
        "true")]
#endif
    public void A_pattern_can_name_a_type_that_only_Lispish_has(string source, string expected)
    {
        using var evaluator = new Evaluator();
        Assert.Equal(expected, evaluator.EvalAll(source).ToSyntax());
    }

    private const string Exprs = """
        (defunion Expr<T>
          (lit (n :type Integer) :as (Expr Integer))
          (yes :as (Expr Boolean))
          (var (name :type String)))

        """;

    // What check says of the source in both modes and what running the call says.
    private static void Judges(string source, string? missing, string call)
    {
        var expected = missing is null ? null : $"match: not exhaustive, missing {missing}";
        foreach (var mode in new[] { "", "(language :types :strict)\n" })
        {
            var found = Found(mode + source).Where(f => f.Severity == 1).Select(f => f.Whole!.Text).ToList();
            Assert.Equal(expected is null ? [] : [expected], found);
        }

        using var evaluator = new Evaluator();
        var ran = Record.Exception(() => evaluator.EvalAll(source + "\n" + call));
        if (expected is null) Assert.Null(ran);
        else Assert.Equal(expected, Assert.IsType<EvalException>(ran).Detail);
    }

    [Theory]
    [InlineData("(defn f [(u :type a)] :returns Integer (match u (a x) 1))", null)]
    [InlineData("(defn f [(u :type a)] :returns Integer (let [v 1] (match u (a x) v)))", null)]
    [InlineData("(def f (fn [(u :type a)] :returns Integer (match u (a x) 1)))", null)]
    [InlineData("(defn f [(u :type a)] :returns Integer (let [u u] (match u (a x) 1)))", "b")]
    [InlineData("(defn f [(u :type a)] :returns Integer (set! u u) (match u (a x) 1))", null)]
    [InlineData("(def (u :type a) (a 1))\n(defn f [_] :returns Integer (match u (a x) 1))", "b")]
    public void A_value_declared_as_one_case_needs_only_that_case(string source, string? missing) =>
        Judges(Types + source, missing, "(f (a 1))");

    [Theory]
    [InlineData("(defn f [(e :type (Expr Boolean))] :returns Integer (match e (var n) 1 (yes) 2))", null, "(f (yes))")]
    [InlineData("(defn f [(e :type (Expr Boolean))] :returns Integer (match e (var n) 1))", "yes", "(f (var \"x\"))")]
    [InlineData("(defn f<T> [(e :type (Expr T))] :returns Integer (match e (lit n) 1 (var v) 2))", "yes", "(f (lit 1))")]
    [InlineData("(defn f<T> [(e :type (Expr T))] :returns Integer (match e (lit n) 1))", "yes and var", "(f (lit 1))")]
    public void A_declared_instance_says_which_cases_are_needed(string source, string? missing, string call) =>
        Judges(Exprs + source, missing, call);

    [Fact]
    public void A_clause_for_a_case_that_the_declared_case_rules_out_warns()
    {
        var found = Assert.Single(Found(Types + "(defn f [(u :type a)] :returns Integer (match u (a x) 1 (b) 2))"));
        Assert.Equal("match: no value of a fits (b)", found.Whole!.Text);
    }

#if NET11_0_OR_GREATER
    [Theory]
    [InlineData("(extend int Sh (sh [x] 1))\n(extend string Sh (sh [x] 2))", null)]
    [InlineData("(extend int Sh (sh [x] 1))", "String")]
    public void A_protocol_pattern_covers_the_members_of_a_dotnet_union_that_satisfy_it(string extends, string? missing)
    {
        var source = $"""
            (defprotocol Sh (sh [x]))
            {extends}
            (defunion V long string)
            (defn f [(v :type V)] :returns Integer (match v (Sh s) 1))
            """;
        var expected = missing is null ? null : $"match: not exhaustive, missing {missing}";
        var found = Found("(language :types :strict)\n" + source).Where(f => f.Severity == 1).Select(f => f.Whole!.Text);
        Assert.Equal(expected is null ? [] : [expected], found);

        using var evaluator = new Evaluator();
        var ran = Record.Exception(() => evaluator.EvalAll(source + "\n(f (new V \"a\"))"));
        if (expected is null) Assert.Null(ran);
        else Assert.Equal(expected, Assert.IsType<EvalException>(ran).Detail);
    }
#endif
}
