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

    /// <summary>The parts of a value that can be opened, or null for one that has none.</summary>
    public static IReadOnlyList<(string Name, SExprBase Value)>? Children(SExprBase value)
    {
        switch (value)
        {
            case List { IsEmpty: false } list:
                return [..list.Select((item, i) => ($"[{i}]", item))];
            case VectorValue { Items.Length: > 0 } vector:
                return [..vector.Items.Select((item, i) => ($"[{i}]", item))];
            case MapValue { Items.Count: > 0 } map:
                return [..map.Items.Select(pair => (pair.Key.ToSyntax(), pair.Value))];
            case SetValue { Items.Count: > 0 } set:
                return [..set.Items.Select((item, i) => ($"[{i}]", item))];
            case DotNetObject { Value: var o } when o is not string and not null && !o.GetType().IsPrimitive:
                return Members(o);
            default:
                return null;
        }
    }

    // The public fields and properties of a .NET object, as the code that is stopped could read them. One that
    // throws is shown as the error, so that a getter with side effects or a fault does not stop the debugger.
    private static IReadOnlyList<(string Name, SExprBase Value)> Members(object o)
    {
        var members = new List<(string, SExprBase)>();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
        foreach (var f in DotNet.MembersOf(o.GetType(), flags).OfType<FieldInfo>().OrderBy(f => f.Name, StringComparer.Ordinal))
            members.Add((f.Name, Read(() => f.GetValue(o))));
        foreach (var p in DotNet.MembersOf(o.GetType(), flags).OfType<PropertyInfo>().Where(p => p.GetIndexParameters().Length == 0)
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
