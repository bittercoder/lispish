using P = Lispish.CoreFormParts;

namespace Lispish;

public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> DefineForms => new()
    {
        ["define"] = new DefineForm().Descriptor
    };
}
