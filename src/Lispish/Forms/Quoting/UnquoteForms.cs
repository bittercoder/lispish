namespace Lispish;

/// <summary>
/// (unquote x) outside a quasiquote, which is an error.
/// </summary>
internal sealed class UnquoteForm() : KernelForm("unquote")
{
    protected override Evaluator.SpecialForm Describe() => new("(unquote x)", "Marks x, inside a quasiquote, to be evaluated and put in its place. ,x is short for it. It is an error outside a quasiquote.")
    {
        Parts = [FormPart.Code("form")]
    };

    public override Step Evaluate(EvalContext context, List form) => throw Outside(form);

    private static EvalException Outside(List form)
    {
        var prefix = Prefix.WrittenAt(form.Position, ",");
        return new($"unquote ({prefix}) can only be used inside a quasiquote (`)", form.Position)
        {
            Explain = _ => new Diagnostic("Nothing to unquote")
            {
                Primary = new Label(default, "this is in code that is run, not in a ` template"),
                Text = $"A {prefix} marks a part of a ` template that is to be evaluated.",
                Hint = $"Leave out the {prefix} to use the value. To build code, write ` before the template, "
                    + $"as in `(println {prefix}x).",
                Fixes = Prefix.Removal(form.Position, prefix)
            }
        };
    }
}

/// <summary>
/// (unquote-splicing x) outside a quasiquote, which is an error.
/// </summary>
internal sealed class UnquoteSplicingForm() : KernelForm("unquote-splicing")
{
    protected override Evaluator.SpecialForm Describe() => new("(unquote-splicing list)", "Marks a list, inside a quasiquote, to have its items put in its place. ,@x is short for it. It is an error outside a quasiquote.")
    {
        Parts = [FormPart.Code("list")],
        Arity = Evaluator.Arity.Unchecked
    };

    public override Step Evaluate(EvalContext context, List form) => throw Outside(form);

    // It is run where no template takes it: with none around it, or in the code of a , or ,@ within one.
    private static EvalException Outside(List form)
    {
        var prefix = Prefix.WrittenAt(form.Position, ",@");
        var message = $"unquote-splicing ({prefix}) can only be used inside a quasiquote (`)";
        return new(message, form.Position)
        {
            Explain = _ => new Diagnostic("Nothing to splice into")
            {
                Primary = new Label(default, "this is in code that is run, not in a ` template"),
                Text = message + ".",
                Hint = $"Write ` before the list that it splices into, as in `(1 {prefix}parts)."
            }
        };
    }
}

file static class Prefix
{
    // ~ and ~@ are the other way to write , and ,@, so an error names the one that was written.
    public static string WrittenAt(SourcePosition at, string comma) =>
        SourceStore.Find(at) is { } source && Fix.OffsetOf(source.Text, at) is { } offset && source.Text[offset] == '~'
            ? comma.Replace(',', '~')
            : comma;

    public static IReadOnlyList<Fix> Removal(SourcePosition at, string prefix) =>
        SourceStore.Find(at) is { } source && Fix.OffsetOf(source.Text, at) is { } offset
        && source.Text.AsSpan(offset).StartsWith(prefix)
            ? [new Fix($"Remove the {prefix}", [new Edit(at, prefix.Length, "")], Confidence.Suggestion)]
            : [];
}
