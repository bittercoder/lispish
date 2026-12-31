using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    private int _gensyms;
    [ThreadStatic] internal static SourcePosition? ExpandingAt; // where the macro call being expanded is

    private void DefineGensym() => DefineBuiltin("gensym", args => args switch
    {
        [] => Gensym("G"),
        [StringValue prefix] => Gensym(prefix.Value),
        _ => throw EvalException.Misused("gensym expects (gensym) or (gensym \"prefix\")")
    }, signature: ["& prefix"], doc: "Makes a symbol that no one has written, as far as can be arranged. Its name starts with the prefix, or G.");

    // (symbol "name") is the symbol with that name, which means what that name means where it is used. It is how a macro
    // makes a name from parts, such as point-x from point and x.
    private void DefineSymbol() => DefineBuiltin("symbol", args => args switch
    {
        [StringValue { Value.Length: 0 }] => throw new EvalException("symbol: a name cannot be empty", default),
        [StringValue name] when name.Value.Any(c => char.IsWhiteSpace(c) || "()[]{}\"'`,;".Contains(c)) =>
            throw new EvalException(
                $"symbol: a name cannot hold spaces, brackets, quotes or semicolons, got {name.ToSyntax()}", default),
        [StringValue name] => new Symbol(name.Value),
        [var other] => throw new EvalException($"symbol: expected a string, got {other.ToSyntax()}", default),
        _ => throw EvalException.Misused("symbol expects (symbol \"name\")")
    }, signature: ["name"], doc: "Gives the symbol with the name, which is a string. A macro uses it to make a name from parts.");

    // A name that no one has written, as far as can be arranged.
    // A name that gensym made, such as message__1.
    internal static bool IsGensym(string? name) =>
        name is not null && name.LastIndexOf("__", StringComparison.Ordinal) is >= 1 and var at && name.Length > at + 2
        && name.AsSpan(at + 2).IndexOfAnyExceptInRange('0', '9') < 0;

    internal Symbol Gensym(string prefix) => new($"{prefix}__{Interlocked.Increment(ref _gensyms)}");

    // A template's names keep their meaning, so binding one would not do what it appears to.
    internal static void RequireBindable(Symbol name, Environment scope)
    {
        RequireAssignable(name);
        // Parameters and other names that a scope is made with are bound without a note of each.
        scope.NoteBinding(FormRegistry.IdOf(name));

        if (name.Home is not null) throw WrittenInTemplate(name);
    }

    // Apart from RequireBindable, so that binding a name makes nothing for the error it does not raise.
    private static EvalException WrittenInTemplate(Symbol name)
    {
        var mean = $"{UnquotePrefix.One(name.Position)}'{name.Name}";
        return new EvalException(
            $"Cannot bind {name.Name}, which is written in a template: use {name.Name}# for a fresh name, or {mean} to mean it",
            name.Position)
        {
            Explain = _ => new Diagnostic("Name written in a template")
            {
                Primary = new Label(default, $"this binds {name.Name}, a name the template wrote"),
                Hint = $"Write {name.Name}# for a fresh name, or {mean} to bind {name.Name} itself."
            }
        };
    }
}
