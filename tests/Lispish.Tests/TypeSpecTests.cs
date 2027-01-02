using System.Text.RegularExpressions;
using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What docs/types/spec.md says that check and the run do today, its known gaps included.</summary>
public sealed partial class TypeSpecTests
{
    private const string Spec = "docs/types/spec.md";

    private static readonly string[] Blocks = [.. Fence().Matches(Text()).Select(m => Unindented(m.Value))];

    [GeneratedRegex(@"^ *```(lisp|text types).*?^ *```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Fence();

    public static TheoryData<string, string> Examples()
    {
        var data = new TheoryData<string, string>();
        foreach (var block in Blocks.Where(b => b.StartsWith("```lisp", StringComparison.Ordinal)))
            data.Add(Info(block)["lisp".Length..].Trim(), Body(block));
        return data;
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void AnExampleDoesWhatItsFenceSays(string says, string code)
    {
        var (loose, strict, runs) = (HasError("loose", code), HasError("strict", code), Runs(code));
        var actual = $"Loose mode {Reports(loose)}, strict mode {Reports(strict)}, and the program {(runs ? "runs" : "fails")}.";

        Assert.True(says switch
        {
            "missed" => !strict && !runs,
            "false-alarm" => loose && runs,
            "reported" => strict,
            "clean" => !strict && runs,
            _ => throw new ArgumentException($"{Spec} has an example marked '{says}', which its table does not list.")
        }, $"{Spec} marks this as '{says}', but that is not what happens. {actual}\n"
           + "If you closed a gap, remove it from the spec. See 'Changing it' there.\n\n" + code);

        static string Reports(bool found) => found ? "reports an error" : "reports no error";
    }

    [Fact]
    public void EachFormHasTheTypeThatIsListed()
    {
        var names = Body(Blocks.Single(b => b.Contains("(defn-async later", StringComparison.Ordinal)));
        var checker = new Checker(() => new Evaluator());
        var listed = Blocks.Where(b => b.StartsWith("```text types", StringComparison.Ordinal))
            .SelectMany(b => Body(b).Split('\n')).ToList();
        var differ = listed.Select(line => (Listed: line, Found: Typed(line.Split(" => ")[0].TrimEnd())))
            .Where(l => l.Listed != l.Found).ToList();

        Assert.NotEmpty(listed);
        Assert.True(differ.Count == 0, $"{Spec} lists other types than check gives, which are:\n"
            + string.Join('\n', differ.Select(l => l.Found)));

        string Typed(string code)
        {
            var before = names + "\n(do ";
            return $"{code,-50} => {checker.TypeAt($"{before}{code})", before.Length)?.Type.ToString() ?? "unknown"}";
        }
    }

    private static bool HasError(string mode, string code) =>
        new Checker(() => new Evaluator()).CheckText($"(language :types :{mode})\n{code}").Any(f => f.Severity == 1);

    private static bool Runs(string code)
    {
        using var evaluator = new Evaluator();
        try
        {
            evaluator.EvalAll(code);
            return true;
        }
        catch (EvalException)
        {
            return false;
        }
    }

    private static string Info(string block) => block[3..block.IndexOf('\n')];

    private static string Body(string block) => string.Join('\n', block.Split('\n')[1..^1]);

    private static string Unindented(string block)
    {
        var indent = block.Length - block.TrimStart().Length;
        return string.Join('\n', block.Split('\n').Select(l => l.Length >= indent ? l[indent..] : l));
    }

    private static string Text()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Lispish.slnx"))) folder = folder.Parent!;
        return File.ReadAllText(Path.Combine(folder.FullName, Spec)).ReplaceLineEndings("\n");
    }
}
