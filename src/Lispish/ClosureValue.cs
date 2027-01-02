using System.Runtime.CompilerServices;
using System.Collections.Immutable;

namespace Lispish;

/// <summary>A user-defined function: its parameters, body, and the environment it was created in.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record ClosureValue(
    string? Name, ImmutableArray<string> Parameters, ImmutableArray<SExprBase> Body, Environment Environment) : AtomBase
{
    internal override string KindName => "Function";

    // Reads each place once, as set! may run in a loop and a type that cannot be read is found by an exception.
    internal static Func<int, (DeclaredParameter, Environment)?> Remembered(
        int count, Func<int, (DeclaredParameter, Environment)?> read)
    {
        StrongBox<(DeclaredParameter, Environment)?>?[]? known = null;
        return at => ((known ??= new StrongBox<(DeclaredParameter, Environment)?>?[count])[at] ??= new(read(at))).Value;
    }

    // What set! holds a parameter to, by its place, where a call of the function does not check it.
    internal Func<int, (DeclaredParameter Declared, Environment Scope)?>? Assigned { get; init; }

    // A function that a macro of the language wraps the program's code in, which recur passes over.
    internal bool IsHelper { get; init; }

    internal bool IsAsync { get; init; }

    // The defserver that made the function.
    internal Aside<ServerDefinition?> Server { get; set; }

    // Told where it is applied, once it has been deprecated.
    internal Aside<Action<SourcePosition>?> Deprecated { get; init; }

    // The fn type that it is held to, once it has arrived where one is declared.
    internal Aside<Contract?> Held { get; init; }

    // Whether (declare pure) was written for it.
    internal bool DeclaredPure { get; init; }

    // The declared types of its parameters; null if none has one, which is all that an untyped call looks at.
    internal ParameterTypes? Types { get; init; }

    // The type that :returns declares, which for an async function is that of what await gives.
    internal DeclaredParameter? Returns { get; init; }

    // The type variables that its name declares.
    internal IReadOnlyList<string> TypeVariables { get; init; } = [];

    // The rules declared between its arguments; null if there are none, which is all that a call looks at.

    internal IReadOnlyList<ArgumentRule>? Rules { get; init; }

    /// <summary>The leading string of its body, which says what it does; null if it has none.</summary>
    public string? Doc { get; init; }

    /// <summary>Whether a parameter takes the remaining arguments, as a list: the last one before any <c>&amp;key</c>.</summary>
    public bool IsVariadic { get; init; }

    /// <summary>How many parameters after the required ones are <c>&amp;optional</c>.</summary>
    public int OptionalCount { get; init; }

    /// <summary>How many parameters, the last ones, are <c>&amp;key</c>.</summary>
    public int KeyCount { get; init; }

    /// <summary>The default expression of each parameter that has one, in step with <see cref="Parameters"/>.</summary>
    public ImmutableArray<SExprBase?> Defaults { get; init; } = [];

    /// <summary>How many arguments must be given.</summary>
    public int Required => Parameters.Length - OptionalCount - KeyCount - (IsVariadic ? 1 : 0);

    internal int RestIndex => Required + OptionalCount;

    internal int FirstKeyIndex => Parameters.Length - KeyCount;

    /// <summary>Whether any number of arguments beyond the optional ones is accepted.</summary>
    public bool TakesMore => IsVariadic || KeyCount > 0;

    // How many arguments a call may give.
    internal (int Least, int Most) Arity => (Required, TakesMore ? int.MaxValue : Required + OptionalCount);

    /// <summary>The parameters as they were written, with their markers and defaults.</summary>
    public IEnumerable<string> Written()
    {
        for (var i = 0; i < Parameters.Length; i++)
        {
            if (i == Required && OptionalCount > 0) yield return "&optional";
            // A & that only holds the named ones is of no interest to a caller.
            if (i == RestIndex && IsVariadic)
            {
                if (KeyCount > 0) continue;
                yield return "&";
            }
            if (i == FirstKeyIndex && KeyCount > 0) yield return "&key";
            var fallback = Defaults.IsDefaultOrEmpty ? null : Defaults[i];
            var declared = Types?.Each[i];
            var name = declared is null ? Parameters[i] : Parameters[i].TrimEnd();
            yield return declared is not null
                ? TypeSyntax.Annotate(name, fallback?.ToSyntax(), declared.InSignature)
                : fallback is null ? name : $"({name} {fallback.ToSyntax()})";
        }
    }

    /// <summary>Whether it was written as a <c>lambda</c> expression, rather than defined by name.</summary>
    internal bool IsLambda { get; init; }

    /// <summary>Whether it was bound to a name that gensym made, and no other since.</summary>
    internal bool IsMacroBound { get; init; }

    /// <summary>Where its name and parameters, or those of a lambda, were written.</summary>
    internal SourcePosition DefinedAt { get; init; }

    public override string ToSyntax() => Name is null ? "#<function>" : $"#<function {Name}>";
}
