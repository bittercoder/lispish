using System.Reflection;

namespace Lispish.DebugAdapter;

/// <summary>What a value is, and what is inside it, for a debugger to show and open.</summary>
internal static class Inspect
{
    public static string TypeOf(SExprBase value) => value switch
    {
        DotNetObject o => o.Value.GetType().Name,
        List => "list",
        VectorValue => "vector",
        MapValue => "map",
        SetValue => "set",
        IntValue => "int",
        StringValue => "string",
        ClosureValue or BuiltinFunction => "function",
        _ => value.GetType().Name.Replace("Value", "").ToLowerInvariant(),
    };

    // More than this of a sequence is not listed, as one can go round for ever.
    private const int MostOfASequence = 10_000;

    /// <summary>The parts of a value that can be opened, or null for one that has none.</summary>
    public static IReadOnlyList<(string Name, SExprBase Value)>? Children(SExprBase value)
    {
        var most = value is ConsSequence or LazySeq ? MostOfASequence : int.MaxValue;
        try
        {
            if (ValueContents.Of(value, most) is { } contents) return Parts(contents, most);
        }
        catch (InvalidOperationException) // changed by another thread while it was read
        {
        }

        return value is DotNetObject { Value: var o } && o is not string && !o.GetType().IsPrimitive ? Members(o) : null;
    }

    private static List<(string, SExprBase)>? Parts(Contents contents, int most)
    {
        List<(string, SExprBase)> parts =
            [.. contents.Items.Select((item, i) => (item.Key is { } key ? Blame.Shown(key) : $"[{i}]", item.Value))];
        if (contents.Count < 0 && parts.Count == most) parts.Add(("...", new StringValue("<more not shown>")));
        return parts.Count > 0 ? parts : null;
    }

    // The public fields and properties of a .NET object, as the code that is stopped could read them. One that
    // throws is shown as the error, so that a getter with side effects or a fault does not stop the debugger.
    public static IReadOnlyList<(string Name, SExprBase Value)> Members(object o)
    {
        var members = new List<(string, SExprBase)>();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        var all = DotNet.MembersOf(o.GetType(), flags);
        foreach (var f in all.OfType<FieldInfo>().OrderBy(f => f.Name, StringComparer.Ordinal))
            members.Add((f.Name, Read(() => f.GetValue(o))));
        foreach (var p in all.OfType<PropertyInfo>().Where(p => p.GetIndexParameters().Length == 0)
                     .OrderBy(p => p.Name, StringComparer.Ordinal))
            members.Add((p.Name, Read(() => p.GetValue(o))));
        return members;
    }

    private static SExprBase Read(Func<object?> get)
    {
        try
        {
            return Evaluator.FromDotNet(get());
        }
        catch (Exception e)
        {
            return new StringValue($"<{(e as TargetInvocationException)?.InnerException?.GetType().Name ?? e.GetType().Name}>");
        }
    }
}
