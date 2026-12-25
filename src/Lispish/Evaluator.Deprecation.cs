using System.Runtime.CompilerServices;

namespace Lispish;

// (deprecate name ...), in lib/core, keeps a deprecated name working and says once that it is used. What is looked for
// on the way to a call is kept to what a program that deprecates nothing would not notice: a function is replaced by one
// that says so and then calls it, and a macro or a generic function is told apart by a test that fails at once.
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

    // Null until a macro is deprecated.
    private ConditionalWeakTable<MacroValue, Notice>? _deprecatedMacros;

    private void Warn(Notice notice, SourcePosition at)
    {
        if (Interlocked.Exchange(ref notice.Told, 1) == 1) return;
        var name = SourceStore.Find(at)?.Name ?? at.File;
        var where = at.IsKnown ? $" (used at {name ?? "input"}:{at.Line}:{at.Column})" : "";
        DeprecationWarning(notice.Deprecation.Message(notice.Deprecation.Name) + where);
    }

    private void WarnIfDeprecated(MacroValue macro, SourcePosition at)
    {
        if (_deprecatedMacros is { } deprecated && deprecated.TryGetValue(macro, out var notice)) Warn(notice, at);
    }

    private void DefineDeprecation() => DefineBuiltin("%deprecated", args =>
    {
        var (name, value) = ((Symbol)args[0], args[1]);
        var notice = new Notice(new Deprecation(
            name.ToSyntax(), ((StringValue)args[2]).Value, args[3] is NilValue ? null : args[3], _loadingCore));
        switch (value)
        {
            case MacroValue macro:
                LazyInitializer.EnsureInitialized(ref _deprecatedMacros).AddOrUpdate(macro, notice);
                return macro;
            case GenericFunction generic:
                generic.Deprecated = at => Warn(notice, at);
                return generic;
            case BuiltinFunction builtin:
                return builtin with
                {
                    Binary = null,
                    Body = (given, at) =>
                    {
                        Warn(notice, at);
                        return builtin.Body(given, at);
                    },
                    Start = (given, at, call) =>
                    {
                        Warn(notice, at);
                        return builtin.Start is { } start ? start(given, at, call) : builtin.Body(given, at);
                    }
                };
            case ClosureValue closure:
                return new BuiltinFunction(closure.Name ?? name.Name, (given, at) => Call(given, at, null))
                {
                    Start = Call, Doc = closure.Doc, Signature = string.Join(' ', closure.Written())
                };

                SExprBase Call(IReadOnlyList<SExprBase> given, SourcePosition at, List? written)
                {
                    Warn(notice, at);
                    return Invoke(closure, [..given], at, written);
                }
            default:
                return value;
        }
    });
}
