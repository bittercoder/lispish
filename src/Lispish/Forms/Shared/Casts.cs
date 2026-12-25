namespace Lispish;

/// <summary>
/// The conversion that cast and as make. The evaluator also asks for it where one is written as an argument of a .NET
/// member, to know the type the member is to be given.
/// </summary>
internal static class Casts
{
    // (cast Type value) converts the value, and fails if it can't be. (as Type value) gives nil if the value isn't
    // already one, or can't be passed as one unchanged.
    public static TypedValue Of(EvalContext context, List form)
    {
        var how = ((Symbol)form.First).Name;
        if (form.Count != 3 || form[1] is not Symbol { Package: null } name)
            throw context.BadForm($"{how} expects ({how} Type value)", form,
                form.Count == 3 ? form[1] : null, form.Count == 3 ? "this is not a type" : null);

        var type = context.FindType(name, forPattern: true);
        var value = context.Eval(form[2]);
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

        // There is no Nullable of these, so there is nothing for as to give.
        if (type == typeof(void) || type.IsByRefLike) throw NoNil(form, type, value);

        // Nothing of a value type can be null, so what as gives is of the nullable type, as it would be in C#.
        return new TypedValue(null, type.IsValueType && Nullable.GetUnderlyingType(type) is null
            ? typeof(Nullable<>).MakeGenericType(type)
            : type);
    }

    private static EvalException NoNil(List form, Type type, SExprBase value)
    {
        var typeName = DotNet.NameOf(type);
        if (type == typeof(void))
            return new EvalException($"as: {typeName} has no values", FormErrors.PartOrForm(form[1], form))
            {
                Explain = _ => new Diagnostic("Type with no values")
                {
                    Primary = new Label(default, $"no value is a {typeName}"),
                    Hint = "Write the type that you want the value as, such as (as System.String value)."
                }
            };

        return new EvalException(
            $"as: {value.ToSyntax()} is not a {typeName}, and as cannot give nil for a ref struct", FormErrors.PartOrForm(form[2], form))
        {
            Explain = at => new Diagnostic("Type mismatch")
            {
                Primary = new Label(default, $"this is {Blame.Describe(value)}"),
                Secondary = form[1].Position.IsKnown && form[1].Position != at
                    ? [new Label(form[1].Position, "a ref struct, which cannot be nil")]
                    : [],
                Text = $"as gives nil for a value that is not of the type. {typeName} is a ref struct, which cannot be nil.",
                Hint = DotNet.IsSpan(type)
                    ? $"Give an array of {DotNet.NameOf(type.GetGenericArguments()[0])}"
                        + (type == typeof(ReadOnlySpan<char>) ? " or a String." : ".")
                    : $"Take out the as: no Lispish value is a {typeName}."
            }
        };
    }
}
