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
            return NotExportedBy(module, member, name[..(slash + 1)], at) with
            {
                Primary = new Label(default, $"{module.Name} does not export {member}")
            };
        }

        if (EnclosingForms(at) is [var form, ..] && form.First is Symbol { Package: null, Name: "cond" } cond
            && !env.TryLookup(cond, out _) && form.Rest.Any(item => IsCondWord(item, env))
            && IsCondWord(new Symbol(name), env))
            return ExplainCondWords(form, env, at.Moved(form.Position.Line, form.Position.Column))
                with { Title = "Unbound symbol", Primary = new Label(default, $"nothing is named {name}") };

        foreach (var around in EnclosingForms(at).Take(2))
        {
            var formAt = at.Moved(around.Position.Line, around.Position.Column);
            var parts = ExplainPartWords(around, formAt, env, name) ?? ExplainClauseWords(around, formAt, env, name);
            if (parts is not null) return parts with { Primary = new Label(default, $"nothing is named {name}") };
        }

        if (ExplainParameterName(name, env, at, target) is { } explained) return explained;

        // Where the program has required a module that exports defun, how to refer it is what it needs.
        if (RequireHint(name, at) is null && ExplainDefn(name, at) is { } defined) return defined;

        var (hint, fixes) = UnboundHint(name, env, at);
        return new Diagnostic("Unbound symbol")
        {
            Primary = new Label(default, $"nothing is named {name}"),
            // With nowhere to put the label, the name has to be said here.
            Text = SourceStore.Find(at) is null ? $"Nothing is named {name}." : null,
            Hint = hint,
            Fixes = fixes
        };
    }

    // (defn add [a b] (+ a b)) or (defun add (a b) (+ a b)), written as define has it.
    private Diagnostic? ExplainDefn(string name, SourcePosition at)
    {
        if (name is not ("defn" or "defun" or "defn-")
            || EnclosingForms(at) is not [var form, ..] || form.Count < 4
            || form.First is not Symbol { Name: var head } || head != name || form[1] is not Symbol function)
            return null;

        var rest = form.Skip(2).ToList();
        var doc = rest[0] is StringValue ? rest[0] : null;
        if (doc is not null) rest.RemoveAt(0);
        if (rest.Count < 2) return null;
        if (TakeParameters(rest) is not { } parameters || rest.Count == 0 || !parameters.All(p => p is Symbol)) return null;

        var written = new List([
            new Symbol("define"), new List([function, .. parameters]), .. doc is null ? [] : new[] { doc }, .. rest
        ]).ToSyntax();
        return new Diagnostic("Unbound symbol")
        {
            Primary = new Label(default, $"nothing is named {name}"),
            Text = "Lispish defines a function with define.",
            ExpectedIntro = "Did you mean:",
            Expected = written.Length > MaxCorrection ? null : written,
            Hint = written.Length > MaxCorrection ? ForeignNames.Hint(name) : null
        };
    }

    // Takes the parameters off the front: a list, or Clojure's [a b], whose brackets are part of the names to Lispish.
    private static System.Collections.Generic.List<SExprBase>? TakeParameters(System.Collections.Generic.List<SExprBase> rest)
    {
        if (rest[0] is List list)
        {
            rest.RemoveAt(0);
            return list.ToList();
        }

        var end = rest.FindIndex(item => item is Symbol { Name: [.., ']'] });
        if (rest[0] is not Symbol { Name: ['[', ..] } || end < 0) return null;
        var names = rest.Take(end + 1).OfType<Symbol>().Select(n => n.Name.Trim('[', ']')).Where(n => n.Length > 0)
            .Select(SExprBase (n) => new Symbol(n)).ToList();
        rest.RemoveRange(0, end + 1);
        return names;
    }

    // (catch e e) or (catch ex ...), where the type has been left out.
    private static EvalException InCatch(EvalException error, Symbol name) =>
        char.IsUpper(name.Name[0]) || name.Name.Contains('.')
            ? error
            : error.Explaining(error.Position, at => new Diagnostic("Unknown .NET type")
            {
                Primary = new Label(default, $"no type is named {name.Name}"),
                Hint = "catch takes a type first, then a name for what was caught, "
                    + "as in (catch System.Exception e (println (.Message e)))."
            });

    // A pattern of match that starts with a name no type or record has, such as (piont p) or (a &).
    private EvalException InPattern(EvalException error, Symbol name, Environment env) =>
        error.Explaining(error.Position, at =>
        {
            if (!EnclosingForms(at).Any(f => f.First is Symbol { Name: "match" or "receive" or "defserver" }))
                return error.Diagnostic;
            return new Diagnostic("Unknown .NET type")
            {
                Primary = new Label(default, $"no type is named {name.Name}"),
                Hint = Suggest.DidYouMean(Suggest.Similar(name.Name, env.TypeNames()))
                    ?? "A list in a pattern is (Type name) or a record with its fields. "
                    + "To match the items of a list, write (list a b) or (list a & more)."
            };
        });

    // The hint for a name a module does not export, and the near ones as fixes.
    private static Diagnostic NotExportedBy(Module module, string name, string prefix, SourcePosition at)
    {
        var exports = module.Exports.Keys.Concat(module.Types.Keys).Order(StringComparer.Ordinal).ToList();
        var near = Suggest.Similar(name, exports);
        // read-csv, where there are read and to-csv.
        if (near.Count == 0 && name.Split('-') is { Length: > 1 } words)
            near = exports.Where(e => e.Split('-').Intersect(words).Any()).Take(4).ToList() is { Count: <= 3 } alike
                ? alike
                : [];
        var spelled = near.Count > 0 && Suggest.Similar(name, exports).Count > 0;
        var meant = near.Select(n => prefix + n).ToList();
        var fixes = FixEdits.Renames(at, prefix + name, meant);
        return new Diagnostic("Not exported")
        {
            Hint = Suggest.DidYouMean(meant)
                ?? (exports.Count == 0
                    ? $"The module {module.Name} exports nothing."
                    : $"The module {module.Name} exports {Suggest.Join(exports)}."),
            // A name that only shares a word is one of the things it could be.
            Fixes = spelled ? fixes : fixes.Select(f => f with { Confidence = Confidence.Suggestion }).ToList()
        };
    }

    private (string? Hint, IReadOnlyList<Fix> Fixes) UnboundHint(string name, Environment env, SourcePosition at)
    {
        if (_forms.Contains(name))
            return ($"{name} is a special form, so it has no value of its own. Wrap it in a lambda.", []);

        if (FieldHint(name, env, at) is { } field) return field;
        if (RequireHint(name, at) is { } required) return required;
        if (name == "string" && SourceStore.Find(at) is { } source && Fix.OffsetOf(source.Text, at) is { } offset
            && source.Text[..offset].TrimEnd().EndsWith("(concatenate", StringComparison.Ordinal))
            return ("The type is given by its name, so quote it: (concatenate 'string ...).",
                Fix.Replace(at, "'string", "Did you mean 'string?") is { } quoted ? [quoted] : []);

        if (DotNet.TryFindType(ExpandAliases(name, env), out _))
            return ($"{name} is a .NET type. Write (new {name} ...) to make one, or {name}:Member for a static member.",
                []);

        if (name.StartsWith('~') && name.Length > 1)
            return ("Lispish unquotes with , and ,@ inside a ` template, not with ~.", []);

        if (WebHint(name, at) is { } web) return (web, []);

        if (NumberHint(name) is { } number) return (number, []);
        if (ForeignNames.Hint(name) is { } foreign) return (foreign, []);

        var near = Suggest.Similar(name,
            env.Bindings().Select(b => b.Name).Concat(env.TypeNames()).Concat(env.AliasNames()));
        return (Suggest.DidYouMean(near), FixEdits.Renames(at, name, near));
    }

    // What lispish-web adds, which plain lispish does not have. Only a call of one, as service and serve are words that a
    // program may well use for something of its own.
    private string? WebHint(string name, SourcePosition at) =>
        name is "defendpoints" or "service" or "serve" or "configure-services" or "configure-app"
        && EnclosingForms(at) is [var form, ..] && form.First is Symbol head && head.Name == name
            ? $"{name} is a form of lispish-web, which runs programs that serve HTTP. Run this program with lispish-web "
              + "in place of lispish. Install it with dotnet tool install --global lispish-web."
            : null;

    // 1.2.3, which is not a number and so is read as a name.
    private static string? NumberHint(string name) => char.IsAsciiDigit(name[0]) && name.Contains('.')
        ? $"{name} is not a number, so it is read as a name. To have it as text, write \"{name}\"."
        : null;

    // Order-totl, where there is a record Order.
    private static (string Hint, IReadOnlyList<Fix> Fixes)? FieldHint(string name, Environment env, SourcePosition at)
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
            var near = Suggest.Similar(field, type.Fields).Select(f => $"{typeName}-{f}").ToList();
            var meant = Suggest.DidYouMean(near);
            return ($"The record {typeName} has no field {field}. {fields}" + (meant is null ? "" : " " + meant),
                FixEdits.Renames(at, name, near));
        }

        return null;
    }

    // A module that has been loaded, by this file or another, may export the name.
    private (string Hint, IReadOnlyList<Fix> Fixes)? RequireHint(string name, SourcePosition at)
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
        var require = $"(require {Written(module, at)} {how})";
        var fix = FixEdits.Insert(
            RequirePlace(at), require + "\n", $"Add {require}", Confidence.Likely);
        return ($"The module {module.Name} exports {member}: {require}", [fix]);
    }

    // The start of the file, or of the line after the module form that has to come first.
    private static SourcePosition RequirePlace(SourcePosition at)
    {
        var first = at.Moved(1, 1);
        if (SourceStore.Find(at)?.Text is not { } text) return first;
        try
        {
            var forms = Parser.ParseAll(text);
            if (forms is not [List { IsEmpty: false, First: Symbol { Name: "module" }, Position: var module }, ..])
                return first;
            var end = Parser.EndOfExpression(text, Fix.OffsetOf(text, module)!.Value)!.Value;
            return at.Moved(text.AsSpan(0, end).Count('\n') + 2, 1);
        }
        catch (ParseException)
        {
            return first;
        }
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
