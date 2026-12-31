namespace Lispish;

internal sealed partial class PartGuides
{
    // The guides of the parameter lists of definitions.
    private static IEnumerable<(string Form, PartGuide Part)> ParameterLists() =>
    [
        ("defgeneric", new("[parameter...]",
            "A vector of the parameters that each method takes, as in [x y].", CallShape.ParameterList)),
    ];
}
