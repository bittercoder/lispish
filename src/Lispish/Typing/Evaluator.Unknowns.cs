namespace Lispish;

// What (unknowns module) answers: the results and parameters of its functions that have no declared type.
public sealed partial class Evaluator
{
    internal SExprBase Unknowns(Symbol? module)
    {
        var scope = module is null ? _replScope ?? _global : ScopeOfModule(module.Name) ?? throw NoModule(module);
        var found = new System.Collections.Generic.List<(bool Worked, string In, SExprBase Entry)>();
        foreach (var (name, value) in scope.Bindings().Where(b => !b.Name.StartsWith('%')))
        {
            var closure = value as ClosureValue ?? (value as BuiltinFunction)?.Async;
            // What was imported belongs to the module that defined it.
            if (closure is null || !ReferenceEquals(closure.Environment, scope) || closure.Name != name) continue;

            if (closure.Returns is null)
            {
                var type = closure.Body.Length > 0 ? CertainType(closure.Body[^1], scope) : null;
                Add(name, new Symbol("result"), $"{name} does not say what it returns",
                    type is null ? "Write :returns and a type after its parameters." : $"Write :returns {type} after its parameters.",
                    type is not null);
            }

            for (var i = 0; i < closure.Parameters.Length; i++)
            {
                if (closure.Types?.Each[i] is not null) continue;
                // A parameter that takes its argument apart is bound to a name that is the pattern.
                var parameter = closure.Parameters[i].TrimEnd();
                var fallback = closure.Defaults.IsDefaultOrEmpty ? null : closure.Defaults[i];
                var type = fallback is null or NilValue ? null : CertainType(fallback, scope);
                Add(name, new Symbol(parameter), $"{parameter} has no declared type",
                    type is null
                        ? $"Write ({parameter} :type T) in place of {parameter}, with the type that it takes."
                        : $"Write ({parameter} {fallback!.ToSyntax()} :type {type}).",
                    type is not null);
            }
        }

        return new List([.. found.OrderByDescending(f => f.Worked).ThenBy(f => f.In, StringComparer.Ordinal).Select(f => f.Entry)]);

        void Add(string name, SExprBase what, string because, string fix, bool worked) =>
            found.Add((worked, name, Entries(("in", new Symbol(name)), ("what", what),
                ("because", new StringValue(because)), ("fix", new StringValue(fix)))));
    }

    // The type of code that can be told without running it: a literal, or a call that declares its result.
    private string? CertainType(SExprBase code, Environment env) => code switch
    {
        not NilValue when TypeSyntax.IsLiteral(code) => TypeOf(code).ToSyntax(),
        List { IsEmpty: false, First: Symbol head } => ResultOfCall(head, env)?.Result?.ToString(),
        _ => null
    };

    private Environment? ScopeOfModule(string name)
    {
        // The program's own module of a name comes before a package's.
        lock (_gate)
            return _required.Values.Select(r => r.Module).Where(m => m?.Name == name)
                .OrderBy(m => PackagePath.Is(m!.Path)).FirstOrDefault()?.Scope;
    }

    private EvalException NoModule(Symbol module)
    {
        var message = $"unknowns: no module named {module.Name} has been loaded";
        return new EvalException(message, module.Position)
        {
            Explain = _ =>
            {
                var near = Suggest.Similar(module.Name, LoadedModuleNames()).ToList();
                return new Diagnostic("Unknown module")
                {
                    Primary = new Label(default, "no loaded module has this name"),
                    Hint = Suggest.DidYouMean(near) ?? "Load it first with require, as in (require \"orders.lsp\").",
                    Fixes = module.Position.IsKnown ? FixEdits.Renames(module.Position, module.Name, near) : []
                };
            }
        };
    }
}
