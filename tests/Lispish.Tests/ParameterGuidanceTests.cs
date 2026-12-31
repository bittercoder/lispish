using System.Runtime.CompilerServices;

namespace Lispish.Tests;

/// <summary>
/// Signature help says how each structured part of a call is written. A part that has a syntax or option names of its own
/// is weak when the cursor on it gets neither a hint nor, inside its brackets, a line of its own. The weak ones are listed
/// in vague-parts.txt, which can only shrink. Set LISPISH_UPDATE_ALLOWLIST=1 to rewrite the file from what is found.
/// </summary>
public class ParameterGuidanceTests
{
    // Parts that are more than an expression, as signatures write them. A new one of these belongs here.
    private static readonly HashSet<string> Structured =
    [
        "[binding...]", "[name value...]", "[name value]", "[name collection [:when test] [:while test] [:let [name value...]]...]",
        "[x ch]", "[i n [result...]]",
        "[parameter...]", "[field...]", "(member name [parameter...] :effect effect)...", "(fn [value parameter...] ...)",
        "(fn [value parameter...] ...)?", "(function [parameter...])...", "(function [parameter...] body...)...",
        "clause...", "(case field...)...", "[(:members member...)]", "(:members member...)?", "[(:default body...)]",
        "[(after milliseconds body...)]", "(catch pattern name [:when test] body...)...", "(finally body...)",
        "[pattern result]...", "[:else result]", "result...", "(:meta entry...)", "(export name...)", "rule...",
        "(Namespace Type...)", "[(KeyType ValueType)]", "(key value)...", "[:key value...]", "#{:function", "[:kind...]",
        "[option...]", "option...", "& options", "& names-and-summaries", "& names-and-expressions", "& changes", "part...",
        "template", "step...", "Type...", "member...", "value...", "children", "ops", "spec of net-format"
    ];

    private static string AllowListPath([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "vague-parts.txt");

    private static List<string> Weak()
    {
        using var evaluator = new Evaluator();
        foreach (var module in Libraries.Names) evaluator.EvalAll($"(require {module})");
        evaluator.EvalAll("(require lispish.frames :as f) (require lispish.duck :as duck)");
        var names = ((StringValue)evaluator.Eval(Parser.ParseAll(
                "(join \" \" (map (fn [n] (str (:name n))) (names :function :generic :macro :special-form)))").First())).Value.Split(' ')
            .Concat(new[] { "f", "duck" }.SelectMany(alias => evaluator.ExportsOfAlias(alias).Select(name => $"{alias}/{name}")))
            .Where(name => !name[(name.LastIndexOf('/') + 1)..].StartsWith('%'))
            .Distinct();

        var helper = new SignatureHelper(evaluator);
        var weak = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        foreach (var way in evaluator.FormOf(name)?.Signatures ?? evaluator.SignaturesOf(name))
        {
            var words = way.Words.ToList();
            for (var i = 0; i < words.Count; i++)
            {
                // What may be left out before the part is left out, so the cursor is where the part is first written.
                var before = words.Take(i).Count(word => !word.StartsWith('['));
                if ((Structured.Contains(words[i]) || Structured.Contains($"{words[i]} of {name}"))
                    && !Guided(helper, $"({name} " + string.Concat(Enumerable.Repeat("x ", before))))
                    weak.Add($"{name} {words[i]}");
            }
        }

        return [.. weak];
    }

    private static bool Guided(SignatureHelper helper, string lead)
    {
        var line = helper.At(lead, lead.Length);
        if (line?.Hint is not null) return true;
        return new[] { "[", "(", "[[", "[(", "{" }.Any(open =>
            helper.At(lead + open, lead.Length + open.Length) is { } inner && inner.Label != line?.Label);
    }

    [Fact]
    public void ThePartsWithoutGuidance_AreExactlyThoseOnTheList()
    {
        var found = Weak();
        if (System.Environment.GetEnvironmentVariable("LISPISH_UPDATE_ALLOWLIST") == "1")
            File.WriteAllLines(AllowListPath(), found);
        var listed = File.Exists(AllowListPath())
            ? File.ReadAllLines(AllowListPath()).Where(l => l.Length > 0).ToList()
            : [];

        var missing = found.Except(listed).ToList();
        var stale = listed.Except(found).ToList();
        Assert.True(missing.Count == 0, "No guidance, and not on vague-parts.txt (give it a hint or a line, don't list it): " + string.Join("; ", missing));
        Assert.True(stale.Count == 0, "Guided now, or gone, but still on vague-parts.txt (remove it): " + string.Join("; ", stale));
    }
}
