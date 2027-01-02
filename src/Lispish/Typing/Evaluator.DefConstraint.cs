namespace Lispish;

public sealed partial class Evaluator
{
    internal const string DefconstraintUsage =
        "(defconstraint name [doc] :on Type [parameter...] :check (fn [value parameter...] ...) :error (fn [value parameter...] message))";

    internal sealed record ConstraintSource(
        Symbol Name, string? Doc, SExprBase[] On, SExprBase[] Parameters, SExprBase Check, SExprBase Error);

    /// <summary>The parts of <c>defconstraint</c>, checked as far as they can be without running it.</summary>
    internal static ConstraintSource ReadDefconstraint(List form)
    {
        var items = form.ToArray();
        if (items.Length < 2 || items[1] is not Symbol { Package: null } name)
            throw Unwritten(form.Position, "this does not declare a constraint", $"defconstraint expects {DefconstraintUsage}");
        if (Constraint.BuiltIn(name.Name) is not null)
            throw Unwritten(name.Position, "this is a built-in constraint",
                $"defconstraint: {name.Name} is a built-in constraint", "Give yours another name.");

        var doc = items.Length > 2 ? items[2] as StringValue : null;
        SExprBase[]? on = null, parameters = null;
        SExprBase? check = null, error = null;
        for (var i = doc is null ? 2 : 3; i < items.Length; i++)
        {
            var value = i + 1 < items.Length ? items[i + 1] : null;
            switch (items[i])
            {
                case KeywordValue { Name: "on" } when value is not null:
                    on = value is VectorValue several ? [.. several.Items] : [value];
                    i++;
                    break;
                case KeywordValue { Name: "check" } when value is not null:
                    check = value;
                    i++;
                    break;
                case KeywordValue { Name: "error" } when value is not null:
                    error = value;
                    i++;
                    break;
                case VectorValue written when parameters is null:
                    parameters = [.. written.Items];
                    break;
                default:
                    throw Unwritten(items[i].Position.IsKnown ? items[i].Position : form.Position,
                        "this is not a part of defconstraint", $"defconstraint: unexpected {items[i].ToSyntax()}");
            }
        }

        var missing = on is not { Length: > 0 } ? ":on" : parameters is null ? "its parameters" : check is null ? ":check" : error is null ? ":error" : null;
        return missing is null
            ? new ConstraintSource(name, doc?.Value, on!, parameters!, check!, error!)
            : throw Unwritten(name.Position, "this is not complete", $"defconstraint: {name.Name} needs {missing}");
    }

    private static EvalException Unwritten(SourcePosition at, string label, string message, string? hint = null) =>
        new(message, at)
        {
            Explain = _ => new Diagnostic("Bad constraint")
            {
                Primary = new Label(default, label),
                Hint = hint ?? "Write what it is on, its parameters, its check and what to say when the check fails, as in "
                    + "(defconstraint even :on Integer [] :check (fn [n] (even? n)) :error (fn [n] \"must be even\"))."
            }
        };

    // The parts of a constraint but for what runs it. A parameter is a name, or (name :type T).
    internal static Constraint Declared(
        ConstraintSource source, Func<SExprBase, TypeExpr> read)
    {
        var parameters = source.Parameters.Select(written =>
        {
            RefuseAdmission(written, "a constraint's parameter");
            var (bare, type) = TypeSyntax.IsAnnotated(written) ? TypeSyntax.Split((List)written) : (written, null);
            return bare is Symbol parameter
                ? new ConstraintParameter(parameter.Name, type is null ? TypeExpr.Any : read(type))
                : throw Unwritten(written.Position.IsKnown ? written.Position : source.Name.Position,
                    "this is not a parameter", $"defconstraint: {written.ToSyntax()} is not a parameter",
                    "Write each parameter as a name, or as (name :type T).");
        }).ToArray();
        return new Constraint(source.Name.Name, source.Doc, [.. source.On.Select(read)], parameters);
    }

    internal Symbol EvalDefconstraint(List form, Environment env)
    {
        var source = ReadDefconstraint(form);
        var name = source.Name;
        RequireBindable(name, env);
        var declared = Declared(source, written => ReadType(written, env));

        SExprBase Function(string option, SExprBase written)
        {
            var value = Eval(written, env);
            return IsCallable(value)
                ? value
                : throw Unwritten(written.Position.IsKnown ? written.Position : form.Position,
                    $"this is {Blame.Describe(value)}", $"defconstraint: the {option} of {name.Name} must be a function",
                    $"Write a function of the value and the parameters, as in {option} (fn [value] ...).");
        }

        var check = Function(":check", source.Check);
        var error = Function(":error", source.Error);
        var at = form.Position;
        var constraint = declared with
        {
            Source = (check, error),
            Reread = source.On.Any(written => NamesAlias(written, env)) ? () => OnNow(source, declared.On, env) : null,
            Run = (value, args) => Answer(Invoke(check, [value, .. args], at), $"the :check of {name.Name}", at),
            Says = (value, args) => Invoke(error, [value, .. args], at) is StringValue said
                    ? said.Value
                    : throw Unwritten(at, "this gives no string",
                        $"the :error of {name.Name} must give a string", "Return the text, such as (str \"has to be at least \" n).")
        };
        env.DefineChecked(name.Name, new ConstraintValue(Judging(constraint, null)));
        _constraints[name.Name] = true;
        return name;
    }

    private bool NamesAlias(SExprBase written, Environment env) =>
        written is Symbol name && ValueWithoutRunning(name.Name, env) is TypeAliasValue;

    // Only a name is read again: a type that holds constraints could lead back to this one. Null where a name can no
    // longer be read, which leaves what was declared.
    private IReadOnlyList<TypeExpr>? OnNow(ConstraintSource source, IReadOnlyList<TypeExpr> declared, Environment env)
    {
        try
        {
            return [.. source.On.Select((written, at) => written is Symbol name ? ReadType(name, env) : declared[at])];
        }
        catch (EvalException)
        {
            return null;
        }
    }

    // The names that defconstraint has made, for completion.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _constraints = new();

    // The constraint of the program's own that a keyword names where a type is written.
    private Constraint? ConstraintNamedBy(string name, Environment env)
    {
        var (first, then) = ScopesOf(new Symbol(name), env);
        return (first.TryLookup(name, out var value) || then?.TryLookup(name, out value) == true)
            && value is ConstraintValue found ? found.Constraint : null;
    }

    // Those that the session has declared or imported, by the names it gives them.
    internal IEnumerable<(string Name, Constraint Constraint)> ConstraintsInSession()
    {
        var scope = _replScope ?? _global;
        return _constraints.Keys.Concat(scope.Bindings().Where(b => b.Value is ConstraintValue).Select(b => b.Name)).Distinct()
            .Select(name => (name, Found: ConstraintNamedBy(name, scope)))
            .Where(c => c.Found is not null).Select(c => (c.name, c.Found!));
    }
}
