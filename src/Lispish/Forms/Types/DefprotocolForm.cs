namespace Lispish;

/// <summary>
/// (defprotocol name (function [parameter...])...).
/// </summary>
internal sealed class DefprotocolForm() : DefinitionForm("defprotocol")
{
    protected override Evaluator.SpecialForm Describe() => new("(defprotocol name (function [parameter...] :returns? type?)...)", "Declares a generic function for each signature, and makes name a type of what satisfies it. A parameter after the first may be (name :type T), and the types are checked on every call. A string after the parameters says what the function does.")
    {
        CheckStatically = static (context, form) => Evaluator.CheckProtocol(form, context.WrittenIn),
        Parts = [FormPart.Defines("name", DefinitionKind.Interface), FormPart.Data("[signature...]")]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, evaluator.EvalDefprotocol);
}
