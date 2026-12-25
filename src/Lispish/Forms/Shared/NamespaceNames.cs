namespace Lispish;

/// <summary>How the forms that ask about namespaces read the one they are given.</summary>
internal static class NamespaceNames
{
    // A namespace is written as it is, or computed by a call such as (first (namespaces System)).
    public static string Argument(EvalContext context, SExprBase argument, string usage)
    {
        var value = argument is List { IsEmpty: false } ? context.Eval(argument) : argument;
        return value is Symbol { Package: null } symbol ? symbol.Name : throw new EvalException(usage, argument.Position);
    }
}
