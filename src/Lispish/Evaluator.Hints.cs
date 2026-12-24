namespace Lispish;

// What more can be said about an error. All of this is worked out only when the error is shown, so it costs nothing to
// code that catches one.
public sealed partial class Evaluator
{
    private EvalException Unbound(Symbol symbol, Environment env, SourcePosition at) =>
        new(UnboundMessage(symbol, env), at) { Explain = where => ExplainUnbound(symbol.Name, env, where) };

    // The .Method that was being called, what it was to be called on as written, and the type that turned out to be.
    private readonly record struct MethodTarget(Symbol Method, SExprBase Written, Type Type);

    // Whether item index of a call of .Method is a name that nothing has.
    private static bool IsUnboundMethodArgument(List call, int index, Environment env) =>
        call.First is Symbol { Package: null } head && head.Name.StartsWith('.')
        && call[index] is Symbol { Package: null } name && !name.Name.Contains('<')
        && !(name.Home ?? env).TryLookup(name, out _);

    // The error for such a name, to be explained knowing what the method was to be called on. That has been evaluated, so
    // its type is known even where the source does not say.
    private EvalException WithTargetType(EvalException error, List call, int index, SExprBase target, Environment env)
    {
        if (DotNet.TargetType(target) is not { } type)
            return error;

        var (method, name) = (new MethodTarget((Symbol)call.First, call[1], type), (Symbol)call[index]);
        var scope = name.Home ?? env; // where it was looked for
        return error.Explaining(error.Position, at => ExplainUnbound(name.Name, scope, at, method));
    }

    private Diagnostic ExplainUnbound(string name, Environment env, SourcePosition at, MethodTarget? target = null)
    {
        var slash = name.IndexOf('/');
        if (slash > 0 && slash < name.Length - 1 && env.TryLookupModuleAlias(name[..slash], out var module))
        {
            var member = name[(slash + 1)..];
            return new Diagnostic("Not exported")
            {
                Primary = new Label(default, $"{module.Name} does not export {member}"),
                Hint = ExportHint(module, member, name[..(slash + 1)])
            };
        }

        if (EnclosingForms(at) is [var form, ..] && form.First is Symbol { Package: null, Name: "cond" } cond
            && !env.TryLookup(cond, out _) && form.Rest.Any(item => IsCondWord(item, env))
            && IsCondWord(new Symbol(name), env))
            return ExplainCondWords(form, env) with { Title = "Unbound symbol", Primary = new Label(default, $"nothing is named {name}") };

        foreach (var around in EnclosingForms(at).Take(2))
            if ((ExplainPartWords(around, env, name) ?? ExplainClauseWords(around, env, name)) is { } parts)
                return parts with { Primary = new Label(default, $"nothing is named {name}") };

        if (ExplainParameterName(name, env, at, target) is { } explained) return explained;

        return new Diagnostic("Unbound symbol")
        {
            Primary = new Label(default, $"nothing is named {name}"),
            // With nowhere to put the label, the name has to be said here.
            Text = SourceStore.Find(at) is null ? $"Nothing is named {name}." : null,
            Hint = UnboundHint(name, env, at)
        };
    }

    private static string ExportHint(Module module, string name, string prefix)
    {
        var exports = module.Exports.Keys.Concat(module.Types.Keys).Order(StringComparer.Ordinal).ToList();
        return Suggest.DidYouMean(Suggest.Similar(name, exports).Select(n => prefix + n).ToList())
            ?? (exports.Count == 0
                ? $"The module {module.Name} exports nothing."
                : $"The module {module.Name} exports {Suggest.Join(exports)}.");
    }

    private string? UnboundHint(string name, Environment env, SourcePosition at)
    {
        if (SpecialForms.Contains(name))
            return $"{name} is a special form, so it has no value of its own. Wrap it in a lambda.";

        return FieldHint(name, env)
            ?? RequireHint(name, at)
            ?? (DotNet.TryFindType(ExpandAliases(name, env), out _)
                ? $"{name} is a .NET type. Write (new {name} ...) to make one, or {name}:Member for a static member."
                : null)
            ?? Suggest.DidYouMean(Suggest.Similar(name,
                env.Bindings().Select(b => b.Name).Concat(env.TypeNames()).Concat(env.AliasNames())));
    }

    // Order-totl, where there is a record Order.
    private static string? FieldHint(string name, Environment env)
    {
        foreach (var typeName in env.TypeNames().OrderByDescending(n => n.Length))
        {
            if (!name.StartsWith(typeName + "-", StringComparison.Ordinal) || !env.TryLookupType(typeName, out var type))
                continue;
            var field = name[(typeName.Length + 1)..];
            var fields = type.Fields.Length switch
            {
                0 => "It has no fields.",
                1 => $"Its field is {type.Fields[0]}.",
                _ => $"Its fields are {Suggest.Join(type.Fields)}."
            };
            var meant = Suggest.DidYouMean(
                Suggest.Similar(field, type.Fields).Select(f => $"{typeName}-{f}").ToList());
            return $"The record {typeName} has no field {field}. {fields}" + (meant is null ? "" : " " + meant);
        }

        return null;
    }

    // A module that has been loaded, by this file or another, may export the name.
    private string? RequireHint(string name, SourcePosition at)
    {
        System.Collections.Generic.List<Module> modules;
        lock (_gate)
            modules = _required.Values.Select(r => r.Module).OfType<Module>()
                .OrderBy(m => m.Name, StringComparer.Ordinal).ToList();

        var slash = name.IndexOf('/');
        var qualified = slash > 0 && slash < name.Length - 1;
        var alias = qualified ? name[..slash] : null;
        var member = qualified ? name[(slash + 1)..] : name;
        var module = modules.FirstOrDefault(m => (m.Exports.ContainsKey(member) || m.Types.ContainsKey(member))
            && (alias is null || m.Name == alias || m.Name.EndsWith("." + alias, StringComparison.Ordinal)));
        if (module is null) return null;

        var how = alias is null ? $":refer ({member})" : $":as {alias}";
        return $"The module {module.Name} exports {member}: (require {Written(module, at)} {how})";
    }

    // How require would name a module from the file the error is in.
    private static string Written(Module module, SourcePosition at)
    {
        if (Libraries.IsLibrary(module.Path)) return module.Name;
        var relative = System.IO.Path.GetRelativePath(FolderOf(at), module.Path).Replace('\\', '/');
        if (relative.StartsWith("..", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(relative))
            return new StringValue(module.Path).ToSyntax();
        return relative == module.Name.Replace('.', '/') + ".lsp" ? module.Name : new StringValue(relative).ToSyntax();
    }
}
