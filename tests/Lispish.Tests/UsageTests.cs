namespace Lispish.Tests;

public class UsageTests
{
    // Names with square brackets or & in their signature that have nothing to leave out: the brackets are written as they
    // are, or what may be missing is only a body, a docstring or more of the same.
    private static readonly string[] NothingToShow =
    [
        "defgeneric", "defmacro", "defmethod", "defn", "defn-async", "defprotocol", "defrecord", "doseq-chan", "extend",
        "fn", "fn-async", "let", "loop", "try", "unless", "using", "when", "when-let", "while",
    ];

    public static TheoryData<string> Names()
    {
        using var evaluator = new Evaluator();
        var completer = new Completer(evaluator);
        var names = new TheoryData<string>();
        foreach (var name in evaluator.Reference().Select(entry => entry.Name).Distinct())
            if (completer.Help(name)?.Example?.Contains('\n') == true)
                names.Add(name);
        return names;
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Every_result_that_a_usage_shows_is_the_one_it_gives(string name)
    {
        using var evaluator = new Evaluator();
        var example = new Completer(evaluator).Help(name)!.Example!;
        var code = "";
        foreach (var line in example.Split('\n'))
        {
            var at = line.IndexOf(";=>", StringComparison.Ordinal);
            if (at < 0)
            {
                if (line.StartsWith("(def", StringComparison.Ordinal)) code += line + "\n";
                continue;
            }

            code += line[..at] + "\n";
            Assert.Equal(line[(at + 3)..].Trim(), evaluator.EvalAll(code).ToSyntax());
            code = "";
        }
    }

    [Fact]
    public void A_name_with_a_part_that_can_be_left_out_has_a_usage()
    {
        using var evaluator = new Evaluator();
        var completer = new Completer(evaluator);
        var missing = evaluator.Reference()
            .Select(entry => (entry.Name, Help: completer.Help(entry.Name)))
            .Where(n => n.Help?.Signature is { } signature
                && (signature.Contains('[') || signature.Contains("&optional") || signature.Contains("&key"))
                && n.Help.Example?.Contains('\n') != true
                && !NothingToShow.Contains(n.Name))
            .Select(n => n.Name)
            .Distinct();

        Assert.Empty(missing);
    }
}
