namespace Lispish;

/// <summary>
/// (defprotocol name (function [parameter...])...).
/// </summary>
internal sealed class DefprotocolForm() : DefinitionForm("defprotocol")
{
    protected override Evaluator.SpecialForm Describe() => new("(defprotocol name (function [parameter...])...)", "Declares a generic function for each signature. A string after the parameters says what the function does.")
    {
        CheckStatically = static (context, form) => Evaluator.CheckProtocol(form, context.WrittenIn),
        Parts = [FormPart.Defines("name", DefinitionKind.Interface), FormPart.Data("[signature...]")]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, Evaluator.EvalDefprotocol);
}
