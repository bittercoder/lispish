namespace Lispish.Tests;

/// <summary>
/// The bar that every form and macro of the language meets, so that someone new to it is told how to write each: a doc,
/// a signature that names the parts, and calls that run, two or more where there is more than one way to write it.
/// What is missing goes in Evaluator.Usages.cs, not on a list of exceptions.
/// </summary>
public class UsageTests
{
    // Names with one way to write them, though their signature has a ... or a square bracket.
    private static readonly string[] OneCallIsEnough =
        ["add!", "as", "base", "check-on-error", "modules", "raise-event", "remove!"];

    // Names whose calls stand for things that only a real program has, or would end the test's process.
    private static readonly string[] NotRun =
    [
        "call", "chan-put", "chan-take", "exit", "from-async-seq", "from-reader", "group-join", "group-leave",
        "module", "needs", "require", "to-writer",
    ];

    // Names that are only called by a process, so their examples are run in one.
    private static readonly string[] InProcess = ["mailbox->chan", "receive", "register", "spawn-link", "spawn-monitor"];

    private static IEnumerable<ReferenceEntry> FormsAndMacros(Evaluator evaluator) =>
        evaluator.Reference().Where(e => e.Kind is "macro" or "special-form").DistinctBy(e => e.Name);

    public static TheoryData<string> Forms()
    {
        using var evaluator = new Evaluator();
        var names = new TheoryData<string>();
        foreach (var entry in FormsAndMacros(evaluator)) names.Add(entry.Name);
        return names;
    }

    public static TheoryData<string> WithExamples()
    {
        using var evaluator = new Evaluator();
        var completer = new Completer(evaluator);
        var names = new TheoryData<string>();
        foreach (var name in evaluator.Reference().Select(entry => entry.Name).Distinct())
            if (completer.Help(name)?.Example is not null && !NotRun.Contains(name))
                names.Add(name);
        return names;
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void A_form_or_macro_says_what_it_does_and_how_it_is_written(string name)
    {
        using var evaluator = new Evaluator();
        var help = new Completer(evaluator).Help(name)!;

        Assert.False(string.IsNullOrWhiteSpace(help.Doc), $"{name} has no doc");
        Assert.True(help.Signature is not null, $"{name} has no signature: declare a shape, or add it to WrittenSignatures");
        Assert.DoesNotMatch("& (args|body|clauses|forms|more|options|parts|plist|steps|written)\\b", help.Signature);
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void A_form_or_macro_shows_enough_calls(string name)
    {
        using var evaluator = new Evaluator();
        var help = new Completer(evaluator).Help(name)!;
        var variable = help.Signature!.Contains("...") || help.Signature.Contains('[') || help.Signature.Contains(" or ");
        var wanted = variable && !OneCallIsEnough.Contains(name) ? 2 : 1;

        var calls = Parser.ParseAll(help.Example ?? "").Count(form => Calls(form, name));

        Assert.True(calls >= wanted, $"{name} is written {help.Signature} and needs {wanted} calls in Usages, not {calls}");
    }

    // Whether the code calls the name anywhere in it.
    private static bool Calls(SExprBase code, string name) => code switch
    {
        List { IsEmpty: false } list => list.First is Symbol head && head.Name == name || list.Any(part => Calls(part, name)),
        VectorValue vector => vector.Items.Any(part => Calls(part, name)),
        _ => false
    };

    [Theory]
    [MemberData(nameof(WithExamples))]
    public async Task Every_example_runs_and_gives_what_it_shows(string name)
    {
#if !NET11_0_OR_GREATER
        Assert.SkipWhen(name == "defunion-types", "unions of .NET types need .NET 11");
#endif
        using var evaluator = new Evaluator();
        var example = new Completer(evaluator).Help(name)!.Example!;
        // What the shortest examples take for granted.
        evaluator.EvalAll("""
            (def x 5) (def items [1 2 3]) (def n 3) (def i 0) (defn risky [] 1) (def ch (chan 100))
            (defn worker [& args] nil) (def server nil) (def token nil)
            """);
        SExprBase Run(string code)
        {
            if (!InProcess.Contains(name)) return evaluator.EvalAll(code);
            var exit = evaluator.EvalAll($"(def got (atom nil))\n(await (wait-exit (spawn (fn-async [] (reset! got (do {code}))))))");
            Assert.Equal(":normal", exit.ToSyntax());
            return evaluator.EvalAll("@got");
        }

        var running = Task.Run(() =>
        {
            var code = "";
            foreach (var line in example.Split('\n'))
            {
                if (line.Contains("; an error", StringComparison.Ordinal) || line.Contains("; waits until", StringComparison.Ordinal))
                    continue;
                var at = line.IndexOf(";=>", StringComparison.Ordinal);
                if (at < 0)
                {
                    code += line + "\n";
                    continue;
                }

                code += line[..at] + "\n";
                Assert.Equal(line[(at + 3)..].Trim(), Run(code).ToSyntax());
                code = "";
            }

            if (Parser.ParseAll(code).Any()) Run(code);
        }, TestContext.Current.CancellationToken);

        await running.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void A_function_with_a_part_that_can_be_left_out_shows_calls_without_it()
    {
        using var evaluator = new Evaluator();
        var completer = new Completer(evaluator);
        var missing = evaluator.Reference()
            .Select(entry => (entry.Name, Help: completer.Help(entry.Name)))
            .Where(n => n.Help?.Signature is { } signature
                && (signature.Contains('[') || signature.Contains("&optional") || signature.Contains("&key"))
                && n.Help.Kind is not ("macro" or "special-form")
                && n.Help.Example?.Contains('\n') != true)
            .Select(n => n.Name)
            .Distinct();

        Assert.Empty(missing);
    }
}
