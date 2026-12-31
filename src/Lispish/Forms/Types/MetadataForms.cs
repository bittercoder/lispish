using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defmeta name "doc" [parameter...] :on targets :repeats true).
/// </summary>
internal sealed class DefmetaForm() : DefinitionForm("defmeta")
{
    protected override Evaluator.SpecialForm Describe() => new(Evaluator.DefmetaUsage, "Declares a metadata key, which (:meta (name argument...)) gives to a definition. The parameters are typed like a function's.")
    {
        CheckStatically = static (_, form) => Evaluator.ReadDefmeta(form),
        Example = "(defmeta owner \"Who looks after it.\" [(team :type String)] :on #{:function})",
        Parts = [FormPart.Defines("name", DefinitionKind.Function), FormPart.Data("[rest...]")],
        Arity = new(4, int.MaxValue, "name", "parameters", ":on")
    };

    protected override SExprBase Define(Evaluator evaluator, List form, Environment env) =>
        evaluator.EvalDefmeta(form, env);
}

/// <summary>
/// (meta x).
/// </summary>
internal sealed class MetaForm() : KernelForm("meta")
{
    protected override Evaluator.SpecialForm Describe() => new("(meta name)", "All the metadata of a definition, or of a field or parameter written as name.field, as a map; nil if it has none.")
    {
        CheckStatically = static (context, form) =>
        {
            if (form.Count != 2) throw Evaluator.BadForm("meta expects (meta name)", form, context.WrittenIn);
        },
        Example = "(meta save)",
        Parts = [P.Value("name")],
        Arity = new(1, 1, "name")
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        if (form.Count != 2) throw Evaluator.BadForm("meta expects (meta name)", form, env);
        return Step.Value(evaluator.EvalMeta(form[1], env));
    }
}

/// <summary>
/// (meta-of x key).
/// </summary>
internal sealed class MetaOfForm() : KernelForm("meta-of")
{
    protected override Evaluator.SpecialForm Describe() => new("(meta-of name key)", "What one metadata key was given on a definition, field or parameter, or nil.")
    {
        CheckStatically = static (context, form) =>
        {
            if (form.Count != 3) throw Evaluator.BadForm("meta-of expects (meta-of name key)", form, context.WrittenIn);
        },
        Example = "(meta-of save since)",
        Parts = [P.Value("name"), P.Value("key")],
        Arity = new(2, 2, "name", "key")
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        if (form.Count != 3) throw Evaluator.BadForm("meta-of expects (meta-of name key)", form, env);
        var key = evaluator.KeyWritten(form[2], env);
        return Step.Value(evaluator.MetaOf(form[1], env)?.Of(key) ?? NilValue.Instance);
    }
}
