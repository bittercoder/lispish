namespace Lispish;

/// <summary>
/// Where the methods of the classes that <c>defclass</c> and the like make call into Lispish. It is public because the
/// emitted code is in another assembly.
/// </summary>
public static class DefinedMethods
{
    private static readonly List<MethodEntry> Entries = [];

    internal static int Register(MethodEntry entry)
    {
        lock (Entries)
        {
            Entries.Add(entry);
            return Entries.Count - 1;
        }
    }

    // The numbers are built into the classes, so an entry that is let go of keeps its place.
    internal static void Release(IEnumerable<int> ids)
    {
        lock (Entries)
            foreach (var id in ids)
                Entries[id] = Entries[id] with { Evaluator = null, Function = NilValue.Instance };
    }

    /// <summary>The function that a method of a named class stands for.</summary>
    public static object Entry(int id)
    {
        lock (Entries) return Entries[id];
    }

    /// <summary>
    /// Calls the function that a method stands for. <paramref name="self"/> is null for a static method. The values of
    /// any out and ref parameters are written back into <paramref name="arguments"/>.
    /// </summary>
    public static object? Invoke(
        object entry, object? self, object?[] arguments, Type returns, Type?[]? byRef) =>
        DotNet.CallDefined((MethodEntry)entry, self, arguments, returns, byRef);

    /// <summary>The values that a constructor passes to its base class's.</summary>
    public static object?[] BaseArguments(object entry, object?[] arguments, Type[] takes) =>
        DotNet.CallBaseArguments((MethodEntry)entry, arguments, takes);

    /// <summary>Adds a handler to an event that stores its handlers.</summary>
    public static void AddHandler<T>(ref T? field, T handler) where T : Delegate
    {
        T? seen, current = field;
        do
        {
            seen = current;
            current = Interlocked.CompareExchange(ref field, (T?)Delegate.Combine(seen, handler), seen);
        } while (current != seen);
    }

    /// <summary>Removes a handler from an event that stores its handlers.</summary>
    public static void RemoveHandler<T>(ref T? field, T handler) where T : Delegate
    {
        T? seen, current = field;
        do
        {
            seen = current;
            current = Interlocked.CompareExchange(ref field, (T?)Delegate.Remove(seen, handler), seen);
        } while (current != seen);
    }
}

/// <summary>A function, and how a .NET method's parameters are given to it.</summary>
internal sealed record MethodEntry(Evaluator? Evaluator, SExprBase Function)
{
    /// <summary>The positions of parameters that are only written, which the function isn't given.</summary>
    public int[] Outputs { get; init; } = [];

    /// <summary>The positions of out and ref parameters, whose values the function gives back.</summary>
    public int[] Written { get; init; } = [];

    /// <summary>The name of the member, for one that has a name.</summary>
    public string? Member { get; init; }
}
