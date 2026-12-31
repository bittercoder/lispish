using Lispish.LanguageServer;

namespace Lispish;

// What (unknowns module) answers: the results and parameters of its functions that have no declared type.
public sealed partial class Evaluator
{
    internal SExprBase Unknowns(Symbol? module, Environment written)
    {
        var scope = module is null ? ScopeAround(written) : ScopeOfModule(module.Name) ?? throw NoModule(module, "unknowns");
        var found = new System.Collections.Generic.List<(bool Worked, string In, SExprBase Entry)>();
        var certain = Certain(scope);
        foreach (var (name, value) in scope.Bindings().Where(b => !b.Name.StartsWith('%')))
        {
            var closure = value as ClosureValue ?? (value as BuiltinFunction)?.Async;
            // What was imported belongs to the module that defined it.
            if (closure is null || !ReferenceEquals(closure.Environment, scope) || closure.Name != name) continue;
            // The test that defunion makes for a union is not the program's to declare.
            if (name.EndsWith('?') && IsUnionName(name[..^1], scope)) continue;

            if (closure.Returns is null)
            {
                var type = Offered(certain.ResultOfClosure(name, closure));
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
                var type = fallback is null or NilValue ? null : Offered(certain.TypeAt($"(do {fallback.ToSyntax()})", 0));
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

    // The module that code is written in, or else the top level.
    private Environment ScopeAround(Environment written)
    {
        System.Collections.Generic.HashSet<Environment> modules;
        lock (_gate) modules = [.. _required.Values.Select(r => r.Module?.Scope).OfType<Environment>()];
        for (var scope = written; scope is not null; scope = scope.Parent)
            if (scope == _global || modules.Contains(scope))
                return scope;
        return _replScope ?? _global;
    }

    // Reads code with what can be told of it without running it: what was written and what was declared, and not what the
    // library says of itself, which was never checked and so is not offered to be declared.
    private Server Certain(Environment scope) => Server.ForCheck(() => this, session: scope, libraryClaims: false);

    private static string? Offered(Inferred? found) =>
        found is null || found.Type.Equals(TypeExpr.Any) || found.Type.Equals(TypeExpr.Nil) || found.Type is NamedType { Name: "Nothing" }
            ? null
            : found.Type.ToString();

    private Environment? ScopeOfModule(string name) => ModuleNamed(name)?.Scope;

    private (Environment Scope, string Path)? ModuleNamed(string name)
    {
        // The program's own module of a name comes before a package's.
        lock (_gate)
            return _required.Values.Select(r => r.Module).OfType<Module>().Where(m => m.Name == name)
                .OrderBy(m => PackagePath.Is(m.Path)).Select(m => ((Environment, string)?)(m.Scope, m.Path)).FirstOrDefault();
    }

    private EvalException NoModule(Symbol module, string form)
    {
        var message = $"{form}: no module named {module.Name} has been loaded";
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
