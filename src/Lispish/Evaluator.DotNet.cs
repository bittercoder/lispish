namespace Lispish;

public sealed partial class Evaluator
{
    // (new Type argument...) makes a .NET object.
    private SExprBase EvalNew(List list, Environment env)
    {
        if (list.Count < 2 || list[1] is not Symbol { Package: null } name)
            throw new EvalException("new expects (new Type argument...)", list.Position);

        var type = DotNet.FindType(name.Name, name.Position);
        var args = list.Rest.Rest.Select(a => Eval(a, env)).ToArray();
        try
        {
            return DotNet.Construct(type, args);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw new EvalException(e.Detail, list.Position);
        }
    }

    // (set! place value) sets a property, field or indexer, where the place is written as it would be to read it.
    private SExprBase EvalSet(List list, Environment env)
    {
        const string usage = "set! expects (set! place value), where a place is Type:Member or (.Member object)";
        if (list.Count != 3) throw new EvalException(usage, list.Position);

        try
        {
            switch (list[1])
            {
                case Symbol { Package: not null } member:
                {
                    var value = Eval(list[2], env);
                    DotNet.WriteStatic(member, value);
                    return value;
                }
                case List { IsEmpty: false, First: Symbol { Package: null } head } place
                    when DotNet.IsMemberName(head.Name):
                {
                    var args = place.Rest.Select(a => Eval(a, env)).ToArray();
                    var value = Eval(list[2], env);
                    DotNet.WriteMember(head.Name, args, value);
                    return value;
                }
                default:
                    throw new EvalException(usage, list.Position);
            }
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw new EvalException(e.Detail, list.Position);
        }
    }
}
