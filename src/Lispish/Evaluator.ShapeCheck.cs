namespace Lispish;

// The checks of a form's shape that running it starts with, made without running it, for an editor to report.
public sealed partial class Evaluator
{
    /// <summary>
    /// The error that running a special form would raise for how it is written, or null. Nothing is evaluated.
    /// </summary>
    /// <param name="defined">The names that the program defines, which may be those of a part, such as then.</param>
    internal EvalException? ShapeError(List form, IReadOnlyCollection<string> defined)
    {
        if (form.IsEmpty || form.First is not Symbol { Package: null } head) return null;
        var env = new Environment(_global);
        foreach (var name in defined) env.Bind(name, NilValue.Instance);
        try
        {
            switch (head.Name)
            {
                case "if": CheckIf(form, env); break;
                case "cond": CheckCond(form, env); break;
                case "let":
                    for (var rest = LetBindings(form, env); !rest.IsEmpty; rest = rest.Rest.Rest) LetName(rest, form);
                    break;
                case "lambda" or "async-lambda": EvalLambda(form, env); break;
                case "define" or "define-async" when form.Count >= 2 && form[1] is List { IsEmpty: false } signature:
                    var named = signature.First as Symbol;
                    MakeClosure(named?.Name, signature.Rest, form.Rest.Rest, env, form.Position);
                    break;
            }

            return null;
        }
        catch (EvalException error)
        {
            return error;
        }
    }

    /// <summary>How few and how many arguments a function of the core library takes, or null if the name is not one.</summary>
    internal (int Required, int Most)? CoreArity(string name)
    {
        foreach (var (bound, value) in _global.Bindings())
            if (bound == name)
                return value switch
                {
                    ClosureValue closure => (closure.Required,
                        closure.TakesMore ? int.MaxValue : closure.Required + closure.OptionalCount),
                    // Such as first and count, whose methods all take the same number.
                    GenericFunction generic => (generic.Arity, generic.Arity),
                    _ => null
                };
        return null;
    }
}
