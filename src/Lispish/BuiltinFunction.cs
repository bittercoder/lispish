
namespace Lispish;

/// <summary>A function implemented in C#. It receives its already-evaluated arguments.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record BuiltinFunction(string Name, Func<IReadOnlyList<SExprBase>, SourcePosition, SExprBase> Body) : AtomBase
{
    internal override string KindName => "Function";

    // Told where it is applied, once it has been deprecated.
    internal Aside<Action<SourcePosition>?> Deprecated { get; init; }

    // The fn type that it is held to, once it has arrived where one is declared.
    internal Aside<Contract?> Held { get; init; }

    /// <summary>
    /// What the function does when given exactly two arguments, if that is worth a route of its own: it saves
    /// allocating an argument array. It must give the same result as <see cref="Body"/> would.
    /// </summary>
    public Func<SExprBase, SExprBase, SExprBase>? Binary { get; init; }

    /// <summary>How it is called; null if not given.</summary>
    public CallSignature? Signature { get; init; }

    /// <summary>What the function does, whose first line says it in brief; null if not written.</summary>
    public string? Doc { get; init; }

    /// <summary>For the test that defrecord makes, such as <c>circle?</c>, the record type it tests for.</summary>
    internal RecordType? Tests { get; init; }

    // Set on a union's test that is made without the union's declaration, as require makes one.
    internal (string Space, string Union)? TestsUnion { get; init; }

    // For the constructor that defrecord makes, the record that it makes.
    internal RecordType? Makes { get; init; }

    /// <summary>For a .NET generic method, the function that calls it with these type arguments.</summary>
    internal Func<Type[], BuiltinFunction>? Specialise { get; init; }

    /// <summary>Whether it is a .NET member, which a cast written as an argument tells the argument's type.</summary>
    internal bool TakesTypes { get; init; }

    /// <summary>For an async function, which is called like a built-in, what it runs.</summary>
    internal ClosureValue? Async { get; init; }

    /// <summary>For an async function, how it is started, given the call that was written.</summary>
    internal Func<IReadOnlyList<SExprBase>, SourcePosition, List?, SExprBase>? Start { get; init; }

    /// <summary>Whether it asks where the program's call was written, as the verbs of a lazy plan do.</summary>
    internal bool KnowsSite { get; init; }

    /// <summary>Whether it asks where the function that it is called in was called from, as <c>%watch</c> does.</summary>
    internal bool KnowsCaller { get; init; }

    public override string ToSyntax() => Async is null ? $"#<builtin {Name}>" : Async.ToSyntax();
}
