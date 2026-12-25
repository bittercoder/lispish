using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (mutable-set [Type] item...) makes a .NET HashSet. With no type written, it is the one all the items share, or else
/// object.
/// </summary>
internal sealed class MutableSetForm() : WaitingForm("mutable-set")
{
    protected override Evaluator.SpecialForm Describe() => new("(mutable-set [Type] item...)", "Makes a .NET HashSet. With no type written, it is the one the items share, or else object.", "Type")
    {
        Redefinable = Redefinition.ByAnyBinding,
        Parts = [P.Value("[item...]")],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        return Step.Value(Make(evaluator, form, env));
    }

    // The items are waited for one at a time, and the set then made of the form with them in it.
    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        var items = form.ToArray();
        var filling = new Filling(items)
        {
            Index = items.Length > 1 && TypeNames.Written(items[1], env) is not null ? 2 : 1
        };
        progress.State = filling;
        return Next(evaluator, form, filling, env);
    }

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        var filling = (Filling)progress.State!;
        filling.Items[filling.Index] = Evaluator.LiteralAt(value, filling.Items[filling.Index]);
        filling.Index++;
        return Next(evaluator, form, filling, env);
    }

    private static Wait Next(Evaluator evaluator, List form, Filling filling, Environment env) =>
        filling.Index < filling.Items.Length
            ? Wait.For(filling.Items[filling.Index], env)
            : Wait.Value(evaluator.Eval(Evaluator.Rebuild(filling.Items, form.Position), env));

    private sealed class Filling(SExprBase[] items)
    {
        public SExprBase[] Items => items;
        public int Index;
    }

    private static SExprBase Make(Evaluator evaluator, List list, Environment env)
    {
        var type = list.Rest.IsEmpty ? null : TypeNames.Written(list[1], env);
        var written = type is null ? list.Rest : list.Rest.Rest;
        var items = written.Select(item => evaluator.Eval(item, env)).ToArray();
        try
        {
            return DotNet.MakeHashSet(type, items);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw Evaluator.PlaceOn(e, e.Blame is { Argument: var index } ? written[index] : null, list.Position);
        }
    }
}
