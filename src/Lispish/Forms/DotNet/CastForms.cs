using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>(cast Type value) and (as Type value), which differ in what they do with a value that is not of the type.</summary>
internal abstract class ConversionForm(string name) : Form(name)
{
    public override Step Evaluate(EvalContext context, List form) =>
        Step.Value(DotNet.ToLispish(Casts.Of(context, form).Value));
}

internal sealed class CastForm() : ConversionForm("cast")
{
    protected override Evaluator.SpecialForm Describe() => new("(cast Type value)", "Converts the value to the .NET type, and fails if it can't be.", "Type")
    {
        WrittenParts = ["Type", "type", "value"],
        Parts = [FormPart.Data("type"), P.Value("value")]
    };
}

internal sealed class AsForm() : ConversionForm("as")
{
    protected override Evaluator.SpecialForm Describe() => new("(as Type value)", "Gives the value if it is already the .NET type, or can be passed as one unchanged, and otherwise nil.", "Type")
    {
        WrittenParts = ["Type", "type", "value"],
        Parts = [FormPart.Data("type"), P.Value("value")]
    };
}

/// <summary>
/// (typeof Type) is the System.Type that the name stands for in the current scope.
/// </summary>
internal sealed class TypeOfForm() : Form("typeof")
{
    protected override Evaluator.SpecialForm Describe() => new("(typeof Type)", "Gives the .NET type, to be passed to a function such as instance?.", "Type")
    {
        WrittenParts = ["Type", "type"],
        Parts = [FormPart.Data("type")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        if (form.Count != 2 || form[1] is not Symbol { Package: null } name)
            throw context.BadForm("typeof expects (typeof Type)", form);
        return Step.Value(new DotNetObject(context.FindType(name, forPattern: true)));
    }
}
