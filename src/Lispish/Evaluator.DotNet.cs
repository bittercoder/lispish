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
}
