namespace Lispish;

/// <summary>
/// (defgeneric name [parameter...]).
/// </summary>
internal sealed class DefgenericForm() : DefinitionForm("defgeneric")
{
    protected override Evaluator.SpecialForm Describe() => new("(defgeneric name [parameter...])", "Binds a generic function with no methods in the current scope.")
    {
        CheckStatically = static (context, form) => Evaluator.ReadDefgeneric(form, context.WrittenIn),
        Parts = [FormPart.Defines("name", DefinitionKind.Generic), FormPart.Data("vector of parameters"), FormPart.Data("[doc]") with { IsBody = true }]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        Evaluator.Reading(form, env, Evaluator.EvalDefgeneric);
}
