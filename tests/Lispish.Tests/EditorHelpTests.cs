using Lispish.EditorHelp;

namespace Lispish.Tests;

// The REPL: the definitions have run, and the code being typed is all there is of the text.
public class EditorHelpTests
{
    [Theory]
    [MemberData(nameof(EditorHelpRows.All), MemberType = typeof(EditorHelpRows))]
    public void The_repl_offers_them(int index, bool closed)
    {
        var (setup, code, cursor, has, lacks) = EditorHelpRows.Row(index, closed);
        using var evaluator = new Evaluator();
        // A definition that is only the start of a form is part of the line being typed.
        var unfinished = setup.StartsWith("(defn g", StringComparison.Ordinal);
        if (!unfinished)
            foreach (var form in Parser.ParseAll(setup))
                evaluator.Eval(form);
        var before = unfinished ? setup : "";

        var found = new Completer(evaluator).Complete(before + code + (unfinished && closed ? ")" : ""), before.Length + cursor);

        foreach (var item in has) Assert.Contains(item, found.Items);
        foreach (var item in lacks) Assert.DoesNotContain(item, found.Items);
    }
}
