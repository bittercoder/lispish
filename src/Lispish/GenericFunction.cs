using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// One implementation of a generic function. It applies when each argument is of the type given for its position;
/// a null type accepts anything. The body is a user's <see cref="ClosureValue"/>, or a <see cref="BuiltinFunction"/>
/// for a built-in method. The position is where the method was defined.
/// </summary>
internal sealed record Method(ImmutableArray<LispType?> Specialisers, SExprBase Body, SourcePosition Position)
{
    public bool IsBuiltIn => Body is BuiltinFunction;

    // How many ways of kinds it was written for at once, as a method for Number is for several.
    public int Breadth { get; init; } = 1;
}

// The types that a function of a protocol is held to on every call, and the scope their tests are run in.
internal sealed record ProtocolSignature(ImmutableArray<DeclaredParameter?> Each, DeclaredParameter? Returns, Environment Scope);

/// <summary>
/// A function made of methods, chosen by the types of all the arguments. Unlike most values it changes, as methods
/// are added to it, so it is equal only to itself.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record GenericFunction : AtomBase
{
    internal override string KindName => "Function";

    // Replaced rather than changed, so that a thread choosing a method works from one set of them throughout.
    private sealed class Table
    {
        public volatile Method[] Methods = [];
    }

    // Shared with the copy that deprecating makes, so that a method added by either name is added to both.
    private readonly Table _table = new();

    private Method[] _methods => _table.Methods;

    // The methods that are written in Lispish.
    internal IEnumerable<ClosureValue> ClosureBodies => _methods.Select(m => m.Body).OfType<ClosureValue>();

    internal GenericFunction(string name, int arity) => (Name, Arity) = (name, arity);

    public string Name { get; }

    /// <summary>The number of arguments every method takes.</summary>
    public int Arity { get; }

    /// <summary>The names of the parameters, if it was made by a program.</summary>
    internal List? Parameters { get; init; }

    internal SourcePosition DefinedAt { get; init; }

    /// <summary>What it does, if that was written.</summary>
    public string? Doc { get; init; }

    /// <summary>The protocol it is a function of, if a program's <c>defprotocol</c> made it.</summary>
    internal string? ProtocolName { get; init; }

    // What a protocol declares of the arguments after the first and of the result, where it declares any.
    internal ProtocolSignature? Signature { get; init; }

    /// <summary>The types that each of its methods is for.</summary>
    internal IEnumerable<ImmutableArray<LispType?>> Specialisers => _methods.Select(m => m.Specialisers);

    /// <summary>A message to use instead of the usual one when given the wrong number of arguments.</summary>
    internal string? ArityError { get; init; }

    /// <summary>An error to use instead of the usual one when no method applies.</summary>
    internal Func<SExprBase[], EvalException>? NoMethodError { get; init; }

    // The fn type that it is held to, once it has arrived where one is declared.
    internal Aside<Contract?> Held { get; init; }

    /// <summary>For one that is deprecated, what says so where it is called.</summary>
    internal Action<SourcePosition>? Deprecated { get; init; }

    /// <summary>Adds a method, replacing any that has the same specialisers.</summary>
    internal void Add(Method method)
    {
        lock (_table)
        {
            var existing = IndexOf(_methods, method.Specialisers);
            if (existing < 0) _table.Methods = [.. _methods, method];
            // A method for a narrower name, such as Integer, stays over one for a wider, however they are ordered.
            else if (method.Breadth <= _methods[existing].Breadth)
            {
                Method[] changed = [.. _methods];
                changed[existing] = method;
                _table.Methods = changed;
            }
        }
    }

    /// <summary>Whether there is a built-in method with these specialisers, which therefore can't be replaced.</summary>
    internal bool HasBuiltInMethod(IReadOnlyList<LispType?> specialisers)
    {
        var methods = _methods;
        return IndexOf(methods, specialisers) is >= 0 and var index && methods[index].IsBuiltIn;
    }

    /// <summary>Whether any method accepts a value of this type as its first argument.</summary>
    internal bool HasMethodFor(LispType? type)
    {
        foreach (var method in _methods)
            if (method.Specialisers[0] is null || method.Specialisers[0] == type) return true;
        return false;
    }

    private static int IndexOf(Method[] methods, IReadOnlyList<LispType?> specialisers) =>
        Array.FindIndex(methods, m => m.Specialisers.SequenceEqual(specialisers));

    /// <summary>The most specific method that applies to the arguments.</summary>
    internal Method Dispatch(SExprBase[] args, SourcePosition at, List? call = null)
    {
        Deprecated?.Invoke(at);
        if (args.Length != Arity)
            throw Evaluator.WrongArity(this, args.Length, at);

        Method? best = null;
        foreach (var method in _methods)
            if (Applies(method, args) && (best is null || IsMoreSpecific(method, best)))
                best = method;

        if (best is not null) return best;
        if (NoMethodError is not null) throw Evaluator.PlaceIn(NoMethodError(args), call, at);
        throw Evaluator.NoMethod(
            this, args, $"{Name}: no method for argument types ({string.Join(", ", args.Select(TypeName))})", at);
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

    public bool Equals(GenericFunction? other) => other is not null && other._table == _table;
    public override int GetHashCode() => RuntimeHelpers.GetHashCode(_table);

    public override string ToSyntax() => $"#<generic {Name}>";
}
