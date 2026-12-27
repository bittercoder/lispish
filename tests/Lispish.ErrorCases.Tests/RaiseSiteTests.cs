namespace Lispish.Tests;

/// <summary>
/// Every place that raises an error should be reached by a case in ErrorCases, whose output is then recorded and judged.
/// The sites that are not yet are listed in ErrorCases/uncovered-raise-sites.txt, which can only shrink: a site that no
/// case reaches and is not listed fails, and so does a listed one that a case now reaches or that has gone.
/// </summary>
// Runs alone: running the cases listens to every exception.
[TestClass(DisableParallelization = true)]
public class RaiseSiteTests
{
    private static string BaselinePath => Path.Combine(ErrorCase.Folder, "uncovered-raise-sites.txt");

    private const string Header =
        "# Raise sites that no case in ErrorCases reaches yet. Do not add to this: write a case. See the writing-errors skill.";

    private static (List<string> Missing, List<string> Stale) Compare(
        IEnumerable<RaiseSite> sites, IReadOnlyList<Hit> hits, IReadOnlyCollection<string> listed)
    {
        var uncovered = sites.Where(site => !hits.Any(site.IsReachedBy)).Select(s => s.Key).ToList();
        return ([.. uncovered.Except(listed)], [.. listed.Except(uncovered)]);
    }

#if NET11_0_OR_GREATER
    [Fact(Skip = RaiseSites.NeedsExactLines,
        SkipUnless = nameof(RaiseSites.LinesAreExact), SkipType = typeof(RaiseSites))]
    public void Every_raise_site_is_reached_by_a_case_or_listed()
    {
        var sites = RaiseSites.All();
        var hits = ErrorCase.All().SelectMany(c => ErrorCaseRunner.Run(c).Hits)
            .Distinct().ToList();
        var listed = File.Exists(BaselinePath)
            ? File.ReadAllLines(BaselinePath).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList()
            : [];
        var (missing, stale) = Compare(sites, hits, listed);

        // record only takes entries away. accept also adds, for bringing in work that was done without cases.
        if (ErrorCaseRunner.Recording)
        {
            var kept = listed.Except(stale);
            if (ErrorCaseRunner.Mode == "accept") (kept, missing) = (kept.Concat(missing), []);
            File.WriteAllLines(BaselinePath, [Header, .. kept.Order(StringComparer.Ordinal)]);
            stale = [];
        }

        Assert.True(missing.Count == 0,
            "A new or reworded way to fail, with no error case. Add a program to tests/Lispish.Tests/ErrorCases that raises " +
            "it, run scripts/record-errors.sh and read the output (see the writing-errors skill):\n  " +
            string.Join("\n  ", missing));
        Assert.True(stale.Count == 0,
            "Now reached by a case, or gone, but still in uncovered-raise-sites.txt (run scripts/record-errors.sh):\n  " +
            string.Join("\n  ", stale));
    }

#endif

    [Fact]
    public void A_new_throw_with_no_case_is_missing()
    {
        const string before = "class C\n{\n    void F() => throw new EvalException(\"old\", at);\n}\n";
        var after = before.Replace("}\n", "    void G(int n)\n    {\n        // throw in a comment\n" +
            "        var s = \"throw\";\n        if (n > 0)\n            throw new EvalException($\"new {n}\", at);\n    }\n}\n");
        var listed = RaiseSites.InCSharp("a.cs", before).Select(s => s.Key).ToList();

        var (missing, stale) = Compare(RaiseSites.InCSharp("a.cs", after), [], listed);

        Assert.Equal(["a.cs | throw new EvalException($\"new {n}\", at)"], missing);
        Assert.Empty(stale);
    }

    [Theory]
    [InlineData("(defn f [x] (raise-error \"new\" :blame x))", "(raise-error \"new\" :blame x)")]
    [InlineData("(defn f [x] (check-arg x (> x 0) \"positive\"))", "(check-arg x (> x 0) \"positive\")")]
    [InlineData("(defn f [x] (if x 1\n(throw (new System.Exception \"new\"))))", "(throw (new System.Exception \"new\"))")]
    [InlineData("(defn f [x] (let [y (raise-error \"new\" :blame x)] y))", "(raise-error \"new\" :blame x)")]
    [InlineData("(def x #{(raise-error \"new\" :blame x)})", "(raise-error \"new\" :blame x)")]
    [InlineData("(def x {:a (raise-error \"new\" :blame x)})", "(raise-error \"new\" :blame x)")]
    public void A_new_raise_in_a_library_with_no_case_is_missing(string source, string form) =>
        Assert.Equal([$"a.lsp | {form}"], Compare(RaiseSites.InLispish("a.lsp", source), [], []).Missing);

    [Fact]
    public void A_site_is_reached_by_its_own_lines_only()
    {
        var sites = RaiseSites.InCSharp("src/a.cs", "void F() {\n    throw new E(\n        \"x\");\n    throw new E(\"y\");\n}\n");

        var (missing, _) = Compare(sites, [new Hit("x", "/repo/src/a.cs", 2, 0)], []);

        Assert.Equal(["src/a.cs | throw new E(\"y\")"], missing);
    }

    [Fact]
    public void A_listed_site_that_is_reached_or_gone_is_stale()
    {
        var sites = RaiseSites.InCSharp("a.cs", "void F() {\n    throw new E(\"x\");\n}\n").ToList();

        var (_, stale) = Compare(sites, [new Hit("x", "a.cs", 2, 0)], [sites[0].Key, "a.cs | throw new E(\"gone\")"]);

        Assert.Equal(2, stale.Count);
    }

    [Fact]
    public void Sites_that_say_the_same_are_told_apart() =>
        Assert.Equal(["a.cs | throw X()", "a.cs | throw X() #2"],
            RaiseSites.Numbered(RaiseSites.InCSharp("a.cs", "void F() { throw X(); throw X(); }")).Select(s => s.Key));
}
