namespace Lispish;

/// <summary>
/// (defconstraint name "doc" :on Type [parameter...] :check f :error g).
/// </summary>
internal sealed class DefconstraintForm() : DefinitionForm("defconstraint")
{
    protected override Evaluator.SpecialForm Describe() => new(Evaluator.DefconstraintUsage, "Declares a constraint, which narrows a type as :name does wherever a type is written, such as (Integer :name). The check is given the value and then what follows the keyword.")
    {
        CheckStatically = static (_, form) => Evaluator.ReadDefconstraint(form),
        Example = "(defconstraint multiple-of :on Integer [(n :type Integer)] :check (fn [value n] (zero? (mod value n))) :error (fn [value n] (str \"must be a multiple of \" n)))",
        Parts = [FormPart.Defines("name", DefinitionKind.Function), FormPart.Data("[rest...]")],
        Arity = new(6, int.MaxValue, "name", ":on", "parameters", ":check"),
        Types = ["Type"]
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        evaluator.EvalDefconstraint(form, env);
}
