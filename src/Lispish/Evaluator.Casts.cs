namespace Lispish;

public sealed partial class Evaluator
{
    private static bool IsCast(SExprBase expression) =>
        expression is List { IsEmpty: false, First: Symbol { Package: null, Name: "cast" or "as" } };

    // An argument of a .NET member. A cast written there also says which type the member is given.
    private SExprBase EvalArgument(SExprBase argument, Environment env)
    {
        // The cast may be what a macro writes.
        var code = TryExpandOnce(argument, env, out _) ? ExpandWhole(argument, env) : argument;
        return IsCast(code) ? EvalCast((List)code, env) : Eval(argument, env);
    }

    private SExprBase EvalCastValue(List form, Environment env)
    {
        var typed = EvalCast(form, env);
        return typed.Value is null ? NilValue.Instance : DotNet.ToLispish(typed.Value);
    }

    // (cast Type value) converts the value, and fails if it can't be. (as Type value) gives nil if the value isn't
    // already one, or can't be passed as one unchanged.
    private TypedValue EvalCast(List form, Environment env)
    {
        var how = ((Symbol)form.First).Name;
        if (form.Count != 3 || form[1] is not Symbol { Package: null } name)
            throw BadForm($"{how} expects ({how} Type value)", form, env,
                form.Count == 3 ? form[1] : null, form.Count == 3 ? "this is not a type" : null);

        Type type;
        try
        {
            type = DotNet.FindType(ExpandAliases(name.Name, name.Home ?? env), name.Position);
        }
        catch (EvalException e)
        {
            e = InPattern(e, name, name.Home ?? env);
            throw e;
        }

        var value = Eval(form[2], env);
        try
        {
            var done = how == "cast"
                ? DotNet.TryCast(value, type, out var result)
                : DotNet.TryAs(value, type, out result);
            if (done) return new TypedValue(result, type);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }

        if (how == "cast")
            throw new EvalException($"cast: cannot cast {value.ToSyntax()} to {DotNet.NameOf(type)}", form.Position);

        // Nothing of a value type can be null, so what as gives is of the nullable type, as it would be in C#.
        return new TypedValue(null, type.IsValueType && Nullable.GetUnderlyingType(type) is null
            ? typeof(Nullable<>).MakeGenericType(type)
            : type);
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
