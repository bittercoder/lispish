namespace Lispish;

public sealed partial class Evaluator
{
    // The cast or as that the code is a form of, if it is one.
    private ConversionForm? ConversionOf(SExprBase code, Environment env) =>
        code is List { IsEmpty: false } list && Meaning(list.First, env)?.Form is ConversionForm conversion
            ? conversion
            : null;

    // An argument of a .NET member. A cast written there also says which type the member is given.
    internal SExprBase EvalArgument(SExprBase argument, Environment env)
    {
        // The cast may be what a macro writes.
        var code = TryExpandOnce(argument, env, out _) ? ExpandWhole(argument, env) : argument;
        return ConversionOf(code, env) is { } conversion
            ? conversion.Convert(new EvalContext(this, env), (List)code)
            : Eval(argument, env);
    }

    // Names are read where the macro is called, which is where the aliases and the types that are meant are.
    private void DefineTypeNames() =>
        DefineBuiltin("type-name?", args =>
            {
                _expansionAsked = true; // a type may be defined after the call was first expanded
                var scope = _expandingIn ?? _global;
                return Boolean(One("type-name?", args) switch
                {
                    Symbol { Package: null } symbol => DotNet.TryFindType(ExpandTypeName(symbol, scope), out _),
                    StringValue text => DotNet.TryFindType(ExpandAliases(text.Value, scope), out _),
                    _ => false
                });
            },
            signature: ["name"], doc: "True if a symbol or string names a type, as in (type-name? 'System.Guid) or (type-name? 'int), or a class defined here. Quote the name, or it is looked up as a variable. A macro gets its arguments as written, so it passes one on unquoted, and the name is read where the macro is called.");
}
