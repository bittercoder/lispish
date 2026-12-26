using System.Collections.Immutable;

namespace Lispish;

/// <summary>The readers, and the modules that bring one with them.</summary>
internal static class Readers
{
    public static Parser.SExpressionReader Lispish { get; } = new Parser.SExpressionReader(Parser.Dialect.Lispish);

    public static ILispReader CommonLisp { get; } = new Parser.SExpressionReader(Parser.Dialect.CommonLisp);

    private static ImmutableDictionary<string, ILispReader> _byModule =
        ImmutableDictionary<string, ILispReader>.Empty.Add("lispish.common-lisp", CommonLisp);

    /// <summary>The reader that requiring a module brings, or null if it brings none.</summary>
    public static ILispReader? Of(string module) => _byModule.GetValueOrDefault(module);

    public static IEnumerable<string> Modules => _byModule.Keys;

    /// <summary>Whether every reader that a module brings has just these capabilities.</summary>
    public static bool AllHave(ReaderCapabilities capabilities) =>
        _byModule.Values.All(reader => reader.Capabilities == capabilities);

    /// <summary>Has a module bring a reader, until what this returns is disposed.</summary>
    /// <exception cref="ArgumentException">The module already brings one.</exception>
    public static IDisposable Register(string module, ILispReader reader)
    {
        ImmutableInterlocked.Update(ref _byModule, (all, _) => all.Add(module, reader), reader);
        return new Registration(module);
    }

    private sealed class Registration(string module) : IDisposable
    {
        public void Dispose() => ImmutableInterlocked.TryRemove(ref _byModule, module, out _);
    }
}
