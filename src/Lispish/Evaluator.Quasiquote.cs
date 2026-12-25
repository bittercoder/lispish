using System.Collections.Immutable;
using P = Lispish.CoreFormParts;

namespace Lispish;

public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> QuotingForms => new()
    {
        ["quote"] = new QuoteForm().Descriptor,
        ["quasiquote"] = new QuasiquoteForm().Descriptor,
        ["unquote"] = new UnquoteForm().Descriptor,
        ["unquote-splicing"] = new UnquoteSplicingForm().Descriptor
    };

    private int _gensyms;
    [ThreadStatic] internal static SourcePosition? ExpandingAt; // where the macro call being expanded is

    private void DefineGensym() => DefineBuiltin("gensym", args => args switch
    {
        [] => Gensym("G"),
        [StringValue prefix] => Gensym(prefix.Value),
        _ => throw EvalException.Misused("gensym expects (gensym) or (gensym \"prefix\")")
    }, signature: "& prefix", doc: "Makes a symbol that no one has written, as far as can be arranged. Its name starts with the prefix, or G.");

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
    }, signature: "name", doc: "Gives the symbol with the name, which is a string. A macro uses it to make a name from parts.");

    // A name that no one has written, as far as can be arranged.
    internal Symbol Gensym(string prefix) => new($"{prefix}__{Interlocked.Increment(ref _gensyms)}");

    // A template's names keep their meaning, so binding one would not do what it appears to.
    internal static void RequireBindable(Symbol name)
    {
        if (name.Home is not null)
            throw new EvalException(
                $"Cannot bind {name.Name}, which is written in a template: "
                + $"use {name.Name}# for a fresh name, or ,'{name.Name} to mean it", name.Position);
    }

}
