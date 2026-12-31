namespace Lispish;

internal sealed partial class PartGuides
{
    // The guides of templates, format strings, pipelines and rules.
    private static IEnumerable<(string Form, PartGuide Part)> SmallLanguages() =>
    [
        ("$", new("template",
            "A string with expressions in braces, as \"{name} has {(+ n 1)}\"; {total:N2} formats one.")),
        ("fstr", new("part...",
            "Strings, expressions and directives such as (:fmt \"N2\" x) or (:each [x coll] part...).",
            new CallShape("(:fmt format value)", "The value shown with a .NET format string such as N2."),
            new CallShape("(:pr value)", "The value as it would be written in code."),
            new CallShape("(:left width part...)", "The parts padded on the right to the width.",
                new PartGuide("part...", "Strings, expressions or directives, joined together.")),
            new CallShape("(:right width part...)", "The parts padded on the left to the width.",
                new PartGuide("part...", "Strings, expressions or directives, joined together.")),
            new CallShape("(:center width part...)", "The parts centred in the width.",
                new PartGuide("part...", "Strings, expressions or directives, joined together.")),
            new CallShape("(:when test part...)", "The parts only where the test is true.",
                new PartGuide("part...", "Strings, expressions or directives, joined together.")),
            new CallShape("(:if test then else)", "One part where the test is true, and else the other."),
            new CallShape("(:each [name coll] part...)", "The parts for each item of a collection.",
                new PartGuide("[name coll]", "A name for each item and the collection, then maybe :sep.",
                    new CallShape("[name coll :sep separator]", "Items in turn, with the separator between them.")),
                new PartGuide("part...", "What is shown for each item, which can use its name.")),
            new CallShape("(:lines part...)", "Each part on a line of its own.",
                new PartGuide("part...", "Strings, expressions or directives, one to a line.")))),
        ("->", new("step...",
            "Calls or functions, each given the value so far as its first argument, as (+ 1) str.")),
        ("->>", new("step...",
            "Calls or functions, each given the value so far as its last argument, as (map inc).")),
        ("doto", new("step...",
            "Calls or functions, each given x as its first argument, as (.Add 1) (.Add 2).")),
        ("quasiquote", new("template",
            "Code to give back unrun, where ~x puts in a value and ~@xs splices a list, as (f ~x ~@xs).")),
        ("net-format", new("spec",
            "A .NET format string, such as \"N2\", \"P1\" or \"yyyy-MM-dd\".")),
        ("check-arg", new("[option...]",
            "Options of raise-error, such as :title, :hint, :label, :actual, :fix or :confidence.")),
        ("declare", new("rule...",
            "Rules such as (exactly-one path url), with only, require, limit, together and others, or pure.")),
        ("with", new("& changes",
            "Fields to change and their new values, in pairs, as in :pages 500.")),
    ];
}
