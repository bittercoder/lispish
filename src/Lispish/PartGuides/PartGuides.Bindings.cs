namespace Lispish;

internal sealed partial class PartGuides
{
    // The guides of the vectors that bind names.
    private static IEnumerable<(string Form, PartGuide Part)> Bindings() =>
    [
        ("let", new("[name value...]",
            "A vector of names and values in turn, as in [x 1 y (+ x 1)].",
            new CallShape("[name value ...]", null,
                new PartGuide("name", "A name, or a vector or map pattern that takes the value apart."),
                new PartGuide("value", "An expression, which sees the names bound before it.")))),
    ];
}
