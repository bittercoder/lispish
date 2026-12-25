namespace Lispish;

// (deprecate name ...), in lib/core, keeps a deprecated name working and says once that it is used. What is deprecated
// is given a notice where it is, which is looked for where it is applied, so it is called as it always was.
public sealed partial class Evaluator
{
    /// <summary>
    /// Told, once for each deprecated definition, that it is used. By default this is written to standard error.
    /// </summary>
    public Action<string> DeprecationWarning { get; set; } = message => Console.Error.WriteLine("Warning: " + message);

    private sealed class Notice(Deprecation deprecation)
    {
        public readonly Deprecation Deprecation = deprecation;
        public int Told;
    }

    private void Warn(Notice notice, SourcePosition at)
    {
        if (Volatile.Read(ref notice.Told) == 1 || Interlocked.Exchange(ref notice.Told, 1) == 1) return;
        var name = SourceStore.Find(at)?.Name ?? at.File;
        var where = at.IsKnown ? $" (used at {name ?? "input"}:{at.Line}:{at.Column})" : "";
        DeprecationWarning(notice.Deprecation.Message(notice.Deprecation.Name) + where);
    }

    private void DefineDeprecation() => DefineBuiltin("%deprecated", args =>
    {
        var (name, value) = ((Symbol)args[0], args[1]);
        var notice = new Notice(new Deprecation(name.ToSyntax(), ((StringValue)args[2]).Value,
            args[3] is NilValue ? null : args[3], EmbeddedSources.IsEmbedded(name.Position.SourceId)));
        var warn = new Aside<Action<SourcePosition>?>(at => Warn(notice, at));
        // A copy is marked, so that the other names that what is deprecated is bound to do not warn: the replacement
        // is often the very function the old name stood for. A generic function is kept, as methods are added to it.
        switch (value)
        {
            case MacroValue macro: return macro with { Deprecated = warn };
            case BuiltinFunction builtin: return builtin with { Deprecated = warn };
            case ClosureValue closure: return closure with { Deprecated = warn };
            case GenericFunction generic:
                generic.Deprecated = warn.Value;
                return generic;
            default:
                throw CannotWarn(name, value);
        }
    });

    private static EvalException CannotWarn(Symbol name, SExprBase value) =>
        new($"deprecate: {name.ToSyntax()} is not a function or a macro", name.Position)
        {
            Details = new Diagnostic("Cannot be deprecated")
            {
                Primary = new Label(name.Position, "using this cannot warn"),
                Text = $"deprecate: {name.ToSyntax()} is not a function or a macro; it is {value.ToSyntax()}",
                Hint = $"Only using a function or a macro warns. To deprecate a value, give it by a function, as in (define ({name.ToSyntax()}) ...)."
            }
        };
}
