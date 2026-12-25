using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (new Type argument...) makes a .NET object.
/// </summary>
internal sealed class NewForm() : Form("new")
{
    protected override Evaluator.SpecialForm Describe() => new("(new Type argument...)", "Makes a .NET object.", "Type")
    {
        Example = "(new System.Text.StringBuilder \"a\")",
        WrittenParts = ["Type", "type"],
        Fits = static f => f.Length >= 2 && f[1] is Symbol,
        Parts = [FormPart.Data("type"), P.Argument("[argument...]")]
    };

    public override Step Evaluate(EvalContext context, List list)
    {
        if (list.Count < 2 || list[1] is not Symbol { Package: null } name)
            throw context.Misshapen("new expects (new Type argument...)", list,
                list.Count >= 2 ? list[1] : null, list.Count >= 2 ? "this is not a type" : null,
                list.Count >= 2 && list[1] is List { IsEmpty: false, First: Symbol generic } genericForm
                    ? $"Write a generic type with angle brackets: {generic.ToSyntax()}<{string.Join(", ", genericForm.Rest.Select(t => t.ToSyntax()))}>."
                    : null);

        if (name.Name is "Type" or "type" && !DotNet.TryFindType(context.ExpandAliases(name.Name, name), out _))
            throw context.BadForm("new expects (new Type argument...)", list);
        var type = context.FindType(name);
        // A loop, as a delegate made of a method of the context is felt where objects are made often.
        var args = new SExprBase[list.Count - 2];
        var next = 0;
        foreach (var argument in list.Rest.Rest) args[next++] = context.EvalArgument(argument);
        try
        {
            return Step.Value(DotNet.Construct(type, args));
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(list.Position);
        }
    }
}
