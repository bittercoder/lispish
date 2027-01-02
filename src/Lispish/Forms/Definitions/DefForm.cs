using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (def name value) binds name in the current scope and returns the symbol, so the REPL echoes the name.
/// </summary>
internal sealed class DefForm() : WaitingForm("def")
{
    protected override Evaluator.SpecialForm Describe() => new("(def name value)", "Binds name to the value in the current scope.")
    {
        CheckStatically = static (context, form) =>
        {
            Target(MetaClause.TakeDef(form).Left, context.WrittenIn, out var type);
            if (type is not null) TypeSyntax.Read(type);
        },
        Example = "(def total 0)",
        WrittenParts = ["name", "value"],
        Fits = static f => f.Length == 3 && f[1] is Symbol,
        Parts = [FormPart.Defines("name"), P.Meta, P.Value("value")],
        Arity = new(2, 2, "name", "value")
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        var (bare, clause) = MetaClause.TakeDef(form);
        Target(bare, env, out _);
        return Step.Value(Define(evaluator, bare, clause, evaluator.Eval(bare[2], env), env));
    }

    public override Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress)
    {
        var bare = MetaClause.TakeDef(form).Left;
        Target(bare, env, out _);
        return Wait.For(bare[2], env);
    }

    public override Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
    {
        var (bare, clause) = MetaClause.TakeDef(form);
        return Wait.Value(Define(evaluator, bare, clause, value, env));
    }

    private static Symbol Define(Evaluator evaluator, List form, List? clause, SExprBase value, Environment env)
    {
        var name = Target(form, env, out var type);
        if (value is NilValue && evaluator.CallsForNothing(form[2], env)) throw Evaluator.NoResult(form[2]);
        if (type is not null) Evaluator.RefuseAdmission(form[1], "a def");
        var declared = type is null ? null : evaluator.ReadDefined(name, type, env);
        if (declared is not null) value = evaluator.CheckDefined(declared, name, value, form[2], env);
        var meta = new MetaSet();
        evaluator.ReadMeta(clause, meta, "value", env);
        env.DefineChecked(name.Name, evaluator.Named(value, name.Name));
        env.Declare(name.Name, declared);
        evaluator.Annotate(env, name.Name, meta, form.Position);
        return name;
    }

    // The name that is bound, with the type written for it, as in (def (port :type Integer) 8080).
    private static Symbol Target(List form, Environment env, out SExprBase? type)
    {
        type = null;
        var target = form.Count >= 2 ? form[1] : null;
        if (target is List annotated && TypeSyntax.IsAnnotated(annotated))
            (target, type) = TypeSyntax.Split(annotated);
        else if (target is List { IsEmpty: false, First: Symbol } signature)
            throw Signature(form, signature);
        if (form.Count != 3) throw Evaluator.BadForm("def expects (def name value)", form, env);
        if (target is not Symbol { Package: null } name)
            throw Evaluator.Misshapen($"def: expected a symbol to define, got {form[1].ToSyntax()}", form, form[1],
                "this is not a name");
        Evaluator.RequireBindable(name, env);
        return name;
    }

    // (def (add a b) body), as define has it.
    private static EvalException Signature(List form, List signature) =>
        new("def expects (def name value)", signature.Position)
        {
            Explain = _ =>
            {
                var written = new List([
                    new Symbol("defn"), signature.First, VectorValue.Of(signature.Rest), .. form.Rest.Rest
                ]);
                var diagnostic = new Diagnostic("Wrong part")
                {
                    Primary = new Label(default, "def names a value, and this is not a name")
                };
                // Without a body the function would be no better written with defn.
                if (form.Count < 3)
                {
                    var shape = $"(defn {signature.First.ToSyntax()} {VectorValue.Of(signature.Rest).ToSyntax()} body...)";
                    return diagnostic with { Hint = $"defn defines a function, as in {shape}." };
                }

                return Evaluator.Corrected(diagnostic, form.Position, form, written, Confidence.Certain,
                    "Write it with defn", "defn defines a function. Did you mean:");
            }
        };
}
