using System.Reflection;
using System.Runtime.ExceptionServices;
using P = Lispish.CoreFormParts;

namespace Lispish;

// (try body... (catch pattern name [:when test] body...)... (finally body...)) and (throw exception). A pattern is an
// exception type, a type with the values some of its properties must have, as in (Type :Property value...), or
// (or pattern...) of those.
public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> ExceptionForms => new()
    {
        ["try"] = new TryForm().Descriptor,
        ["throw"] = new ThrowForm().Descriptor
    };
}
