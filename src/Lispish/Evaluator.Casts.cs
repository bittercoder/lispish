namespace Lispish;

public sealed partial class Evaluator
{
    private static bool IsCast(SExprBase expression) =>
        expression is List { IsEmpty: false, First: Symbol { Package: null, Name: "cast" or "as" } };

    // An argument of a .NET member. A cast written there also says which type the member is given.
    internal SExprBase EvalArgument(SExprBase argument, Environment env)
    {
        // The cast may be what a macro writes.
        var code = TryExpandOnce(argument, env, out _) ? ExpandWhole(argument, env) : argument;
        return IsCast(code) ? DotNetForms.Cast(new EvalContext(this, env), (List)code) : Eval(argument, env);
    }

    // Names are read where the macro is called, which is where the aliases and the types that are meant are.
    private void DefineTypeNames() =>
        DefineBuiltin("type-name?", args =>
            {
                _expansionAsked = true; // a type may be defined after the call was first expanded
                var scope = _expandingIn ?? _global;
                return Boolean(One("type-name?", args) switch
                {
                    Symbol { Package: null } symbol => DotNet.TryFindType(ExpandAliases(symbol.Name, symbol.Home ?? scope), out _),
                    StringValue text => DotNet.TryFindType(ExpandAliases(text.Value, scope), out _),
                    _ => false
                });
            },
            signature: "name", doc: "True if the symbol or string names a type, such as int, System.Guid or a class defined here. Inside a macro, it is read where the macro is called.");
}
