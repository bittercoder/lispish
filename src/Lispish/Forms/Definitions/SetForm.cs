using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (set! place value) sets a variable, property, field or indexer, where the place is written as it would be to read it.
/// </summary>
internal sealed class SetForm() : KernelForm("set!")
{
    protected override Evaluator.SpecialForm Describe() => new("(set! place value)", "Sets a property, field or indexer, where the place is a variable, Type:Member or (.Member object).")
    {
        Check = static (context, form) => Check(context, form),
        WrittenParts = ["place", "value"],
        Parts = [P.Place("place") with { MemberIsWritten = true }, P.Value("value")]
    };

    public override Step Evaluate(EvalContext context, List list)
    {
        var (evaluator, env) = Reach(context);
        try
        {
            switch (Evaluator.WithColon(list[1], env))
            {
                case Symbol written when Evaluator.MayBeChain(written) && Evaluator.DotChain(written, env) is { } chain:
                {
                    if (evaluator.PlaceOwner(chain, list.Position, env) is not { } owner) return Step.Value(NilValue.Instance);
                    var value = context.Eval(list[2]);
                    DotNet.WriteMember("." + chain.Links[^1].Name, [owner], value);
                    return Step.Value(value);
                }
                case Symbol { Package: null } variable:
                {
                    Evaluator.RequireAssignable(variable);
                    var value = evaluator.CheckAssigned(variable, context.Eval(list[2]), list, env);
                    if (!env.Assign(variable.Name, value)) throw evaluator.Unbound(variable, env, variable.Position.IsKnown ? variable.Position : list.Position);
                    return Step.Value(value);
                }
                case Symbol { Package: not null } member:
                {
                    var value = context.Eval(list[2]);
                    DotNet.WriteStatic(Evaluator.ExpandMember(member, env), value);
                    return Step.Value(value);
                }
                default: // Check lets no other place through than a member of an object.
                {
                    var place = (List)Evaluator.WithColon(list[1], env);
                    var head = (Symbol)place.First;
                    var args = new SExprBase[place.Count - 1];
                    for (var i = 0; i < args.Length; i++) args[i] = context.EvalArgument(place[i + 1]);
                    // Reading a struct from a member gives a copy, so changing it would change nothing else.
                    if (args is [DotNetObject { Value: ValueType and not Enum } or TypedValue { Value: ValueType and not Enum }, ..] && Evaluator.IsMemberUse(place[1], env))
                        throw Evaluator.CopyOfStruct(head.Name, default);
                    var value = context.Eval(list[2]);
                    // The indices are written in the place, after the member and its object, and the value after it.
                    DotNet.WriteMember(head.Name, args, value, e => Evaluator.PlaceOn(
                        e, e.Blame!.Argument + 2 < place.Count ? place[e.Blame.Argument + 2] : list[2], list.Position));
                    return Step.Value(value);
                }
            }
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(list.Position);
        }
    }

    private const string Usage =
        "set! expects (set! place value), where a place is a variable, Type:Member or (.Member object)";

    // There is a place and a value, and the place is written as one that can be set.
    private static void Check(EvalContext context, List list)
    {
        if (list.Count != 3) throw context.BadForm(Usage, list);
        // Any name can be set, and whatever else can be read as a member.
        if (Evaluator.WithColon(list[1], context.WrittenIn) is not Symbol && !context.MayBeMemberPlace(list[1])) throw NotAPlace(list);
    }

    private static EvalException NotAPlace(List list) =>
        Evaluator.Misshapen(Usage, list, list[1], "this is not a place that can be set");
}
