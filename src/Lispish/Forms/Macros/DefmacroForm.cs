using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (defmacro name (parameter...) body...) binds a macro in the current scope.
/// </summary>
internal sealed class DefmacroForm() : KernelForm("defmacro")
{
    protected override Evaluator.SpecialForm Describe() => new("(defmacro name (parameter...) [doc] body...)", "Binds a macro: it is given the unevaluated arguments of a call, and gives the code to evaluate in its place. A string before more body forms is its doc.")
    {
        Example = "(defmacro twice (x) `(do ,x ,x))",
        WrittenParts = ["name", "parameter", "parameters", "body"],
        Fits = static f => f.Length >= 4 && f[1] is Symbol && f[2] is List,
        Parts = [FormPart.Defines("name", DefinitionKind.Macro), P.NameList("list of parameters"), P.Deferred("body...")],
        MayWait = true
    };

    // (defmacro name (parameter...) body...) binds a macro in the current scope.
    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        if (form.Count < 4 || form[1] is not Symbol { Package: null } name || form[2] is not List parameters)
            {
            var (wrong, label) = form.Count < 4 ? (null, null)
                : form[1] is not Symbol ? (form[1], "this is not a name") : (form[2], "this is not a list of parameters");
            throw Evaluator.BadForm("defmacro expects (defmacro name (parameter...) body...)", form, env, wrong, label);
        }
        // A module may make its own of some forms, for a program to ask for; see IsRedefined.
        var special = evaluator.Forms.Find(name.Name);
        var redefines = special?.Redefinable == Redefinition.ByModuleMacro && env.ModuleName is not null;
        if (special is not null && !redefines)
            throw new EvalException($"defmacro: {name.Name} is a special form", name.Position);
        if (redefines) Evaluator.SpecialFormsRedefined = true;

        Evaluator.RequireBindable(name);
        CheckPattern(parameters, new HashSet<string>(StringComparer.Ordinal));
        var body = form.Rest.Rest.Rest;
        var doc = Evaluator.TakeDoc(ref body);
        env.Define(name.Name,
            new MacroValue(name.Name, parameters, [..body], env) { DefinedAt = parameters.Position, Doc = doc });
        evaluator.MacrosChanged();
        return Step.Value(name);
    }

    private static void CheckPattern(List pattern, HashSet<string> names)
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
                CheckPattern(nested, names);
            }
            else if (parameter is not Symbol { Package: null } symbol)
            {
                throw new EvalException(
                    $"Parameters must be symbols or lists, got {parameter.ToSyntax()}", parameter.Position);
            }
            else if (!names.Add(symbol.Name))
            {
                throw Evaluator.DuplicateParameter($"Duplicate parameter: {symbol.Name}", symbol, pattern);
            }
            else
            {
                Evaluator.RequireBindable(symbol);
            }
        }
    }
}
