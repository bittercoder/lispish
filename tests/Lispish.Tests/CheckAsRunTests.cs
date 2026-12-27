using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>
/// What check says of how a form is written is what running it says. Each special form is written with a few parts of
/// a few kinds, and both are asked.
/// </summary>
public sealed class CheckAsRunTests
{
    private const string Before = "(def v 1)\n";

    // Values that evaluate, so that what running raises is about the form and not about them.
    private static readonly string[] Items = ["1", "\"s\"", "v", "(v)", "()", ":k"];

    // What is said of a form that is not written as it should be.
    private static readonly string[] ShapeTitles = ["Missing part", "Too many parts", "Wrong part"];

    private static IEnumerable<string> Written(string form)
    {
        yield return $"({form})";
        foreach (var a in Items)
        {
            yield return $"({form} {a})";
            foreach (var b in Items)
            {
                yield return $"({form} {a} {b})";
                if (a == b) yield return $"({form} {a} {b} {b})";
            }
        }
    }

    public static TheoryData<string> Forms => [.. Evaluator.SpecialForms];

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task Check_says_what_running_says(string form)
    {
        var server = Server.ForCheck(() => new Evaluator());
        var differences = new System.Collections.Generic.List<string>();
        foreach (var call in Written(form))
        {
            var source = Before + call;
            var found = server.CheckText("file:///check.lsp", source)
                .Where(f => f.Code == "bad-form").Select(f => f.Whole).FirstOrDefault();
            var ran = await Run(source);
            var shape = ran is not null && ShapeTitles.Contains(ran.Title);

            if (found is null)
            {
                if (shape) differences.Add($"{call}: running says {ran!.Title}: {ran.Primary?.Text}, check nothing");
            }
            else if (ran is null || ran.Title != found.Title || ran.Primary?.Text != found.Primary?.Text)
            {
                differences.Add($"{call}: check says {found.Title}: {found.Primary?.Text}, "
                    + $"running {(ran is null ? "nothing" : $"{ran.Title}: {ran.Primary?.Text}")}");
            }
        }

        Assert.True(differences.Count == 0, string.Join("\n", differences));
    }

    private const string CommonLisp = "(require lispish.common-lisp)\n";

    public static TheoryData<string> Definitions =>
    [
        "(defn g [] 1)",
        "(defn g [a] a)",
        "(defn g \"Gives a.\" [a] a)",
        "(defn g [a\n       b] a)",
        "(defn g [a &optional b] a)",
        "(defn g [a &optional (b 2)] a)",
        "(defn g [a &key b] a)",
        "(defn g [a & more] a)",
        "(def g (fn [a] a))",
        "(def g (fn-async [a] a))",
        "(defn-async g [a] a)",
        "(defmacro g [a] a)",
        "(defmacro g [[a b] c] c)",
        "(defrecord g [x y])",
        "(defgeneric g [a b])",
        "",
        // The forms that Common Lisp code keeps.
        CommonLisp + "(define (g) 1)",
        CommonLisp + "(define (g a) a)",
        CommonLisp + "(define (g a b) a)",
        CommonLisp + "(define g (lambda (a) a))",
        CommonLisp + "(define (g a &optional b) a)",
        CommonLisp + "(define (g a &optional (b 2)) a)",
        CommonLisp + "(define (g a &key b) a)",
        CommonLisp + "(define (g a & more) a)",
        CommonLisp + "(define (g a\n           b) a)",
        CommonLisp + "(define-async (g a) a)",
        CommonLisp + "(defmacro g (a) a)",
        CommonLisp + "(defmacro g (a & more) a)",
        CommonLisp + "(defmacro g ((a b) c) c)",
        CommonLisp + "(defrecord g (x y))",
        CommonLisp + "(defgeneric g (a b))",
        CommonLisp + "(define g (fn [a] a))",
        CommonLisp + "(def g (lambda (a) a))"
    ];

    // A count that running refuses is shown by check as running shows it, and one that it takes is not reported. The
    // names with no definition here are those of the core library.
    [Theory, MemberData(nameof(Definitions))]
    public async Task A_wrong_count_is_shown_as_running_shows_it(string definition)
    {
        var server = Server.ForCheck(() => new Evaluator());
        string[] calls = definition.Length > 0
            ? ["(g)", "(g 1)", "(g 1 2)", "(g 1 2 3)", "(g [1 2])", "(g :a 1 :b 2)"]
            : ["(first)", "(first 1 2)", "(count)", "(abs)", "(abs 1 2)", "(identity 1 2 3)"];
        var differ = new List<string>();
        foreach (var call in calls)
        {
            var source = $"{definition}\n{call}";
            var found = server.CheckText("file:///check.lsp", source).SingleOrDefault(f => f.Code == "wrong-arity");
            var ran = await Run(source) is { Title: "Wrong number of arguments" } raised ? raised : null;
            var (shown, expected) = (found?.Whole is { } whole ? Told(whole) : null, ran is null ? null : Told(ran));
            if (shown != expected) differ.Add($"{call}: run says {expected}, check says {shown}");
            // The editor shows the message alone, which says it in the same words.
            if (found is { Whole: { } said }
                && !found.Message.StartsWith(said.ExpectedIntro.TrimEnd(':') + " but is given ", StringComparison.Ordinal))
                differ.Add($"{call}: the message is {found.Message}");
        }

        Assert.True(differ.Count == 0, string.Join("\n", differ));
    }

    // What a diagnostic says, leaving out which text its places are in.
    private static string Told(Diagnostic d) =>
        $"{d.Title}; {d.Primary?.Text}; {string.Join(", ", d.Secondary.Select(l => $"{l.At.Line}:{l.At.Column} {l.Text}"))}; "
        + $"{d.ExpectedIntro} {d.Expected}";

    private static async Task<Diagnostic?> Run(string source)
    {
        try
        {
            await new Evaluator().EvalAllAsync(source);
            return null;
        }
        catch (EvalException e)
        {
            return e.Diagnostic;
        }
    }
}
