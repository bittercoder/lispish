using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>
/// What check says of how a form is written is what running it says. Each special form is written with a few parts of
/// a few kinds, and both are asked.
/// </summary>
public sealed class CheckAsRunTests
{
    private const string Before = "(define v 1)\n";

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

    [Theory]
    [InlineData("(define (g a) a)\n(g 1 2)")]
    [InlineData("(define g (lambda (a) a))\n(g)")]
    [InlineData("(define (g a &optional b) a)\n(g)")]
    [InlineData("(define (g a & more) a)\n(g)")]
    [InlineData("(defmacro m (a) a)\n(m)")]
    [InlineData("(defrecord p (x y))\n(p 1)")]
    [InlineData("(defgeneric m (a))\n(m 1 2)")]
    [InlineData("(first 1 2)")]
    [InlineData("(count)")]
    public async Task A_wrong_count_is_shown_as_running_shows_it(string source)
    {
        var server = Server.ForCheck(() => new Evaluator());
        var found = Assert.Single(server.CheckText("file:///check.lsp", source), f => f.Code == "wrong-arity").Whole;
        var ran = await Run(source);

        Assert.NotNull(found);
        Assert.Equal(Told(ran!), Told(found!));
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
