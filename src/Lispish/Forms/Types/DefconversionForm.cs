using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defconversion [(name :type From)] :returns To body...).
/// </summary>
internal sealed class DefconversionForm() : DefinitionForm("defconversion")
{
    protected override Evaluator.SpecialForm Describe() => new(Evaluator.DefconversionUsage, "Converts one type to another. A call converts by itself where a From is given and a To is wanted, and (cast To value) does it too. With :explicit only cast and :accepts use it. One without :explicit has to be pure. Write it in the module that defines From or To.")
    {
        CheckStatically = static (_, form) => Evaluator.ReadDefconversion(form),
        Example = "(defrecord Celsius [(degrees :type Double)])\n(defconversion [(c :type Celsius)] :returns Double (:degrees c))",
        WrittenParts = ["From", "To", "name", "body"],
        Parts =
        [
            FormPart.Data("[:explicit]") with { Optional = false, Special = PartSpecial.Flag }, P.Parameters("vector of parameters"),
            P.Option(":returns"), P.Deferred("body...")
        ],
        Arity = new(4, int.MaxValue, "parameter", ":returns", "type", "body"),
        MakesFunction = true
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        evaluator.EvalDefconversion(form, env);
}
