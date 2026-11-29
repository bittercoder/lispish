namespace Lispish;

// Functions on lists. Wherever a list is expected, nil is accepted and treated as the empty list.
public sealed partial class Evaluator
{
    private void DefineListFunctions()
    {
        DefineBuiltin("cons", args => args.Count == 2
            ? List.Cons(args[0], AsList(args[1], "cons"))
            : throw new EvalException("cons takes exactly two arguments", default));

        DefineBuiltin("list", args => new List(args.ToArray()));
        DefineListAccessor("empty?", list => Boolean(list.IsEmpty));
        DefineListAccessor("first", list => list.IsEmpty ? NilValue.Instance : list.First);
        DefineListAccessor("rest", list => list.IsEmpty ? List.Empty : list.Rest);

        // The traditional names are the very same functions.
        Alias("car", "first");
        Alias("cdr", "rest");
    }

    private void DefineListAccessor(string name, Func<List, SExprBase> body) =>
        DefineBuiltin(name, args => args.Count == 1
            ? body(AsList(args[0], name))
            : throw new EvalException($"{name} takes exactly one argument", default));

    private void Alias(string alias, string name)
    {
        _global.TryLookup(name, out var value);
        _global.Define(alias, value);
    }

    private static List AsList(SExprBase value, string name) => value switch
    {
        List list => list,
        NilValue => List.Empty,
        _ => throw new EvalException($"{name}: expected a list, got {value.ToSyntax()}", default)
    };
}
