using System.Runtime.CompilerServices;
using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>
/// The types of what the language provides. Every public name has a typed signature or is listed in untyped.txt, which
/// can only shrink. Set LISPISH_UPDATE_ALLOWLIST=1 to rewrite the file from what is found.
/// </summary>
public class LibraryTypeTests
{
    private static string AllowListPath([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "untyped.txt");

    private static List<string> Untyped()
    {
        using var evaluator = new Evaluator();
        foreach (var module in Libraries.Names) evaluator.EvalAll($"(require {module})");
        var names = ((StringValue)evaluator.Eval(Parser.ParseAll(
            "(join \" \" (map (fn [n] (str (lispish-name-name n))) (names :function :generic :macro :special-form)))").First())).Value.Split(' ');
        return
        [
            .. names
                .Where(name => !name[(name.LastIndexOf('/') + 1)..].StartsWith('%'))
                .Where(name => evaluator.SignaturesOf(name) is var ways
                    && (ways.Count == 0 || ways.Any(way => way.Parameters.Any(p => p.Type is null))))
                .Distinct()
                .Order(StringComparer.Ordinal)
        ];
    }

    [Fact]
    public void TheUntypedNames_AreExactlyThoseOnTheAllowList()
    {
        var found = Untyped();
        if (System.Environment.GetEnvironmentVariable("LISPISH_UPDATE_ALLOWLIST") == "1")
            File.WriteAllLines(AllowListPath(), found);
        var listed = File.Exists(AllowListPath())
            ? File.ReadAllLines(AllowListPath()).Where(l => l.Length > 0).ToList()
            : [];

        var missing = found.Except(listed).ToList();
        var stale = listed.Except(found).ToList();
        Assert.True(missing.Count == 0, "Untyped, and not on untyped.txt (give it types, don't list it): " + string.Join(" ", missing));
        Assert.True(stale.Count == 0, "Typed, or gone, but still on untyped.txt (remove it): " + string.Join(" ", stale));
    }

    [Fact]
    public void Each_declared_type_is_of_a_parameter_that_the_name_has()
    {
        using var evaluator = new Evaluator();
        var wrong = LibraryTypes.Declared.SelectMany(entry =>
        {
            var ways = evaluator.SignaturesOf(entry.Name);
            if (ways.Count == 0) return [entry.Name + " (not a name)"];
            return entry.Parameters.Where(p => !ways.Any(w => w.Parameters.Any(q => q.Name == p)))
                .Select(p => $"{entry.Name} {p}");
        }).ToList();
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("take", "(take n coll)\nTypes: n Number, coll (or Seq nil). Returns (or Seq nil).\n")]
    [InlineData("println", "(println & xs)\n")]
    public void Doc_shows_the_types_that_say_something(string name, string start)
    {
        using var evaluator = new Evaluator();
        var doc = ((StringValue)evaluator.Eval(Parser.ParseAll($"(doc-string '{name})").First())).Value;
        Assert.StartsWith(start, doc);
        Assert.Equal(name == "take", doc.Contains("Types:"));
    }

    [Fact]
    public void A_name_that_a_program_defines_again_has_no_types_of_the_librarys()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn take [n coll] n)");
        Assert.All(evaluator.SignaturesOf("take")[0].Parameters, p => Assert.Null(p.Type));
    }

    private static List<string> Messages(string source) =>
    [
        .. Server.ForCheck(() => new Evaluator()).CheckText("file:///check.lsp", source)
            .Where(f => f.Code == "wrong-type").Select(f => f.Message)
    ];

    [Theory]
    [InlineData("(take \"two\" [1 2])", "take: n must be Number, but was given \"two\", a String")]
    [InlineData("(count 5)", "count: x must be (or Seq String nil), but was given 5, an Integer")]
    [InlineData("(map inc 5)", "map: coll must be (or Seq nil), but was given 5, an Integer")]
    [InlineData("(concat [1] :a)", "concat: colls must be (or Seq nil), but was given :a, a Keyword")]
    [InlineData("(defn f [(s :type String)] (inc s))", "inc: x must be Number, but was given s, which is declared String")]
    public void Check_judges_what_a_built_in_is_given(string source, string message) =>
        Assert.Equal(message, Assert.Single(Messages(source)));

    [Theory]
    [InlineData("(take 2 [1])\n(count nil)\n(count \"a\")\n(first nil)\n(max 1 \\a)")]
    [InlineData("(-> [1] (take 2))\n(->> 2 (inc))")]
    [InlineData("(defn take [n coll] n)\n(take \"two\" [1])")]
    [InlineData("(let [count identity] (count 5))")]
    [InlineData("(chan :drop)\n(chan 2 :slide)")]
    public void Check_says_nothing_of_what_a_built_in_takes(string source) => Assert.Empty(Messages(source));
}
