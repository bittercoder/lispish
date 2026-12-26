using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (add! event handler) and (remove! event handler), where the event is written as Type:Event or (.Event object).
/// </summary>
internal abstract class ChangeEventForm(string name, bool add) : BuiltInForm(name)
{
    public override Step Evaluate(EvalContext context, List list)
    {
        var form = Name;
        string Usage() => $"{form} expects ({form} event handler), where an event is Type:Event or (.Event object)";
        if (list.Count != 3) throw context.BadForm(Usage(), list);

        try
        {
            switch (context.ReadMemberPlace(list[1], list.Position))
            {
                case ObjectMember(var member, var arguments):
                    DotNet.ChangeEvent(member, arguments, context.Eval(list[2]), add);
                    break;
                case StaticMember(var member):
                    DotNet.ChangeStaticEvent(member, context.Eval(list[2]), add);
                    break;
                case NilMember:
                    break;
                default:
                    throw context.Misshapen(Usage(), list, list[1], "this is not an event",
                        add ? "add! subscribes to a .NET event, as in (add! button.Click handler). To add to a set or a map, use conj."
                            : "remove! takes a handler off a .NET event. To remove from a set, use disj.");
            }
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(list.Position);
        }

        return Step.Value(NilValue.Instance);
    }
}

internal sealed class AddHandlerForm() : ChangeEventForm("add!", add: true)
{
    protected override Evaluator.SpecialForm Describe() => new("(add! event handler)", "Adds a handler to a .NET event, written as Type:Event or (.Event object).")
    {
        WrittenParts = ["event", "handler"],
        Parts = [P.Place("event"), P.Value("handler")]
    };
}

internal sealed class RemoveHandlerForm() : ChangeEventForm("remove!", add: false)
{
    protected override Evaluator.SpecialForm Describe() => new("(remove! event handler)", "Removes a handler from a .NET event, written as Type:Event or (.Event object).")
    {
        WrittenParts = ["event", "handler"],
        Parts = [P.Place("event"), P.Value("handler")]
    };
}
