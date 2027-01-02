using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defmacro name [parameter...] body...) binds a macro in the current scope.
/// </summary>
internal sealed class DefmacroForm() : KernelForm("defmacro")
{
    protected override Evaluator.SpecialForm Describe() => new("(defmacro name [parameter...] [doc] [:returns type] body...)", "Binds a macro: it is given the unevaluated arguments of a call, and gives the code to evaluate in its place. A string before more body forms is its doc.")
    {
        CheckStatically = static (context, form) =>
            Check(Reach(context).Item1, MetaClause.Take(form, 2).Left, context.WrittenIn, running: false),
        Example = "(defmacro twice [x] `(do ~x ~x))",
        WrittenParts = ["name", "parameter", "parameters", "body"],
        Fits = static f => f.Length >= 4 && f[1] is Symbol && f[2] is List or VectorValue,
        Parts = [FormPart.Defines("name", DefinitionKind.Macro), P.Meta, P.NameList("vector of parameters"), P.Option(":returns"), P.Deferred("body...")],
        MayWait = true
    };

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        (form, var clause) = MetaClause.Take(form, 2);
        var (name, parameters, types) = Check(evaluator, form, env, running: true);
        var meta = new MetaSet();
        evaluator.ReadMeta(clause, meta, "macro", env);
        var body = form.Rest.Rest.Rest;
        var doc = Evaluator.TakeDoc(ref body);
        var returns = evaluator.DeclaredResult(ref body, env, running: true);
        doc ??= returns is null ? null : Evaluator.TakeDoc(ref body);
        var shape = MacroShape.Take(name, parameters, ref body, doc, env.TryLookup("declare", out _), out var onlyCounts);
        env.Define(name.Name,
            new MacroValue(name.Name, parameters, [..body], env)
                { DefinedAt = form[2].Position, Doc = doc, Declared = shape, ShapeOnlyCounts = onlyCounts, Types = types, Returns = returns });
        evaluator.Annotate(env, name.Name, meta, form.Position);
        evaluator.MacrosChanged();
        return Step.Value(name);
    }

    private static (Symbol Name, List Parameters, ParameterTypes? Types) Check(
        Evaluator evaluator, List form, Environment env, bool running)
    {
        // A :returns and its type are no body.
        var bodiless = form.Count < 4
            || DefnLayout.AfterReturns(form, form.Count > 4 && form[3] is StringValue ? 4 : 3) == form.Count;
        if (bodiless || form[1] is not Symbol { Package: null } name || BindingList.Of(form[2], "defmacro") is not { } list)
        {
            var (wrong, label) = bodiless ? (null, null)
                : form[1] is not Symbol ? (form[1], "this is not a name") : (form[2], "this is not a vector of parameters");
            throw Evaluator.BadForm("defmacro expects (defmacro name [parameter...] body...)", form, env, wrong, label);
        }

        var (bare, written) = Evaluator.SplitTypes(list);
        var parameters = Lists(bare);
        var types = written is null ? null : evaluator.DeclaredTypes(parameters, written, list, env, running);
        Evaluator.RequireBindable(name, env);
        CheckPattern(parameters, new HashSet<string>(StringComparer.Ordinal), env);
        return (name, parameters, types);
    }

    // A pattern's vectors become lists, as that is what takes an argument apart.
    internal static List? Parameters(SExprBase written) =>
        BindingList.Of(written, "defmacro") is { } list ? Lists(Evaluator.SplitTypes(list).Parameters) : null;

    private static List Lists(List list)
    {
        foreach (var parameter in list) RefuseLists(parameter);
        return (List)BindingList.Deep(list);
    }

    private static void RefuseLists(SExprBase pattern)
    {
        if (pattern is List) BindingList.Of(pattern, "defmacro");
        foreach (var inner in BindingList.Items(pattern) ?? List.Empty) RefuseLists(inner);
    }

    private static void CheckPattern(List pattern, HashSet<string> names, Environment env)
    {
        var index = -1;
        var marked = false;
        foreach (var parameter in pattern)
        {
            index++;
            if (Evaluator.IsRestMarker(parameter))
            {
                if (marked || index != pattern.Count - 2) throw Evaluator.BadRestMarker(parameter.Position);
                marked = true;
            }
            else if (parameter is Symbol { Package: null, Name: ['&', ..] } unknown)
            {
                throw Evaluator.UnknownMarker(unknown);
            }
            else if (parameter is List nested)
            {
                CheckPattern(nested, names, env);
            }
            else if (parameter is not Symbol { Package: null } symbol)
            {
                throw new EvalException(
                    $"Parameters must be symbols or vectors, got {parameter.ToSyntax()}", parameter.Position)
                {
                    Explain = _ => new Diagnostic("Wrong part")
                    {
                        Primary = new Label(default, "this is not a name"),
                        Hint = "A parameter is a name, or a vector that takes an argument apart, such as [name value]."
                    }
                };
            }
            else if (!names.Add(symbol.Name))
            {
                throw Evaluator.DuplicateParameter($"Duplicate parameter: {symbol.Name}", symbol, pattern);
            }
            else
            {
                Evaluator.RequireBindable(symbol, env);
            }
        }
    }
}
