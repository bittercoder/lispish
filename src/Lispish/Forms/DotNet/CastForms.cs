using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (cast Type value) and (as Type value), which differ in what they do with a value that is not of the type. The evaluator
/// also asks them for the conversion where one is written as an argument of a .NET member, to know the type the member is
/// to be given.
/// </summary>
internal abstract class ConversionForm(string name) : BuiltInForm(name)
{
    public override Step Evaluate(EvalContext context, List form)
    {
        var converted = Convert(context, form);
        return Step.Value(Sized(converted));
    }

    // A sized integer type gives, or keeps, the size.
    protected static SExprBase Sized(TypedValue converted) =>
        Sizes.Cast(DotNet.ToLispish(converted.Value), converted.Type);

    /// <summary>The value of the form, with the type it is to be passed as.</summary>
    public TypedValue Convert(EvalContext context, List form)
    {
        var name = Check(context, form);
        var value = context.Eval(form[2]);
        if (!TryOwn(context, form, name, value, out var made))
            return Converting(context, form, TypeNamed(context, name, forPattern: true), value);
        var held = DotNet.Natural(made)!;
        return new TypedValue(held, held.GetType());
    }

    /// <summary>What a defconversion of the program's own makes of the value, where this form uses them.</summary>
    protected virtual bool TryOwn(EvalContext context, List form, Symbol name, SExprBase value, out SExprBase made)
    {
        made = value;
        return false;
    }

    protected TypedValue Converting(EvalContext context, List form, Type type, SExprBase value)
    {
        try
        {
            if (TryConvert(value, type, out var result)) return new TypedValue(result, type);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }

        return NotOfType(form, type, value);
    }

    // A type that the program or .NET has by the name wins over Lispish's, such as String, for one of .NET's.
    internal static Type TypeNamed(EvalContext context, Symbol name, bool forPattern = false)
    {
        var written = context.ExpandAliases(name);
        return DotNet.TryFindWritten(written, out var type) ? type : context.FindType(name, forPattern);
    }

    // The name of the type, where the form is written as it should be.
    protected Symbol Check(EvalContext context, List form)
    {
        if (form.Count == 3 && form[1] is Symbol { Package: null } name) return name;
        throw context.BadForm($"{Name} expects ({Name} Type value)", form,
            form.Count == 3 ? form[1] : null, form.Count == 3 ? "this is not a type" : null);
    }

    protected abstract bool TryConvert(SExprBase value, Type type, out object? result);

    /// <summary>What the form comes to for a value that cannot be made one of the type.</summary>
    protected abstract TypedValue NotOfType(List form, Type type, SExprBase value);
}

/// <summary>(cast Type value) converts the value, and fails if it can't be.</summary>
internal sealed class CastForm() : ConversionForm("cast")
{
    protected override Evaluator.SpecialForm Describe() => new("(cast Type value)", "Converts the value to the .NET type, and fails if it can't be.", "Type")
    {
        CheckStatically = (context, form) => Check(context, form),
        WrittenParts = ["Type", "type", "value"],
        Parts = [FormPart.Data("type"), P.Value("value")]
    };

    protected override bool TryOwn(EvalContext context, List form, Symbol name, SExprBase value, out SExprBase made) =>
        context.TryOwnConversion(name, value, form.Position, out made);

    // A record stays the Lispish value that it is, where .NET would be given the object.
    public override Step Evaluate(EvalContext context, List form)
    {
        var name = Check(context, form);
        var value = context.Eval(form[2]);
        if (TryOwn(context, form, name, value, out var made)) return Step.Value(made);
        var converted = Converting(context, form, TypeNamed(context, name, forPattern: true), value);
        return Step.Value(Sized(converted));
    }

    protected override bool TryConvert(SExprBase value, Type type, out object? result) =>
        DotNet.TryCast(value, type, out result);

    protected override TypedValue NotOfType(List form, Type type, SExprBase value) =>
        throw new EvalException($"cast: cannot cast {value.ToSyntax()} to {DotNet.NameOf(type)}", form.Position);
}

/// <summary>
/// (as Type value) gives nil if the value isn't already one, or can't be passed as one unchanged.
/// </summary>
internal sealed class AsForm() : ConversionForm("as")
{
    protected override Evaluator.SpecialForm Describe() => new("(as Type value)", "Gives the value if it is already the .NET type, or can be passed as one unchanged, and otherwise nil.", "Type")
    {
        CheckStatically = (context, form) => Check(context, form),
        WrittenParts = ["Type", "type", "value"],
        Parts = [FormPart.Data("type"), P.Value("value")]
    };

    protected override bool TryConvert(SExprBase value, Type type, out object? result) =>
        DotNet.TryAs(value, type, out result);

    protected override TypedValue NotOfType(List form, Type type, SExprBase value)
    {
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

/// <summary>
/// (typeof Type) is the System.Type that the name stands for in the current scope.
/// </summary>
internal sealed class TypeOfForm() : BuiltInForm("typeof")
{
    protected override Evaluator.SpecialForm Describe() => new("(typeof Type)", "Gives the .NET type, to be passed to a function such as instance?.", "Type")
    {
        CheckStatically = static (context, form) => Check(context, form),
        WrittenParts = ["Type", "type"],
        Parts = [FormPart.Data("type")]
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var name = Check(context, form);
        return Step.Value(new DotNetObject(context.FindType(name, forPattern: true)));
    }

    private static Symbol Check(EvalContext context, List form) =>
        form.Count == 2 && form[1] is Symbol { Package: null } name
            ? name
            : throw context.BadForm("typeof expects (typeof Type)", form);
}
