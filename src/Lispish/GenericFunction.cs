using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// One implementation of a generic function. It applies when each argument is of the type given for its position;
/// a null type accepts anything. The body is a <see cref="ClosureValue"/> or a <see cref="BuiltinFunction"/>.
/// </summary>
internal sealed record Method(ImmutableArray<LispType?> Specialisers, SExprBase Body);

/// <summary>
/// A function made of methods, chosen by the types of all the arguments. Unlike most values it changes, as methods
/// are added to it, so it is equal only to itself.
/// </summary>
public sealed record GenericFunction : AtomBase
{
    private readonly List<Method> _methods = [];

    internal GenericFunction(string name, int arity) => (Name, Arity) = (name, arity);

    public string Name { get; }

    /// <summary>The number of arguments every method takes.</summary>
    public int Arity { get; }

    /// <summary>Adds a method, replacing any that has the same specialisers.</summary>
    internal void Add(Method method)
    {
        var existing = _methods.FindIndex(m => m.Specialisers.SequenceEqual(method.Specialisers));
        if (existing < 0) _methods.Add(method);
        else _methods[existing] = method;
    }

    /// <summary>The body of the most specific method that applies to the arguments.</summary>
    internal SExprBase Dispatch(SExprBase[] args, SourcePosition at)
    {
        if (args.Length != Arity)
            throw new EvalException($"{Name} takes {Arity} argument(s) but was given {args.Length}", at);

        Method? best = null;
        foreach (var method in _methods)
            if (Applies(method, args) && (best is null || IsMoreSpecific(method, best)))
                best = method;

        return best?.Body ?? throw new EvalException(
            $"{Name}: no method for argument types ({string.Join(", ", args.Select(TypeName))})", at);
    }

    private static bool Applies(Method method, SExprBase[] args)
    {
        for (var i = 0; i < args.Length; i++)
            if (method.Specialisers[i] is { } type && BuiltinType.Of(args[i]) != type) return false;
        return true;
    }

    // Both apply to the same arguments, so they can only differ in which positions are specialised. The first
    // position where one is and the other isn't decides.
    private static bool IsMoreSpecific(Method a, Method b)
    {
        for (var i = 0; i < a.Specialisers.Length; i++)
            if (a.Specialisers[i] is null != b.Specialisers[i] is null)
                return a.Specialisers[i] is not null;
        return false;
    }

    private static string TypeName(SExprBase value) => BuiltinType.Of(value)?.Name ?? "unknown";

    public bool Equals(GenericFunction? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);

    public override string ToSyntax() => $"#<generic {Name}>";
    public override string ToString() => ToSyntax();
}
