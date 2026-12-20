using System.Runtime.CompilerServices;
using System.Reflection;
using System.Reflection.Emit;

namespace Lispish;

internal static partial class DotNet
{
    // C# 15's closed class: abstract, marked IsClosedTypeAttribute, and extended only in the assembly that has it. A class
    // that Lispish makes is in an assembly of its own, so what it stands for instead is the module that defined it.
    private static readonly Type? ClosedAttributeType =
        typeof(object).Assembly.GetType("System.Runtime.CompilerServices.IsClosedTypeAttribute");

    // What Lispish made closed: the module, and the classes that have extended it since.
    // Weakly, as the types of a disposed evaluator are unloaded.
    private static readonly ConditionalWeakTable<Type, Tuple<string, System.Collections.Generic.List<Type>>> MadeClosed = new();

    /// <summary>Whether the runtime has closed classes, which it has from .NET 11.</summary>
    public static bool HasClosedTypes => ClosedAttributeType is not null;

    public static bool IsClosed(Type type) => ClosedAttributeType is not null && !ContainsBuilder(type) && type.IsDefined(ClosedAttributeType, inherit: false);

    /// <summary>The classes that extend a closed class directly: those of its assembly, or those that Lispish has made.</summary>
    public static IReadOnlyList<Type> ClosedCases(Type type)
    {
        lock (MadeClosed)
            if (MadeClosed.TryGetValue(type, out var made)) return [.. made.Item2];
        try
        {
            return [.. type.Assembly.GetTypes().Where(t => t.BaseType == type)];
        }
        catch (ReflectionTypeLoadException e)
        {
            return [.. e.Types.OfType<Type>().Where(t => t.BaseType == type)];
        }
    }

    /// <summary>The highest closed class the type extends, or is, which has all of its cases below it.</summary>
    public static Type? ClosedRoot(Type type)
    {
        Type? root = null;
        for (var t = type; t is not null; t = t.BaseType)
            if (IsClosed(t)) root = t;
        return root;
    }

    /// <summary>What of a closed class is not covered: its cases, or theirs where a case is closed too.</summary>
    public static IEnumerable<string> ClosedMissing(Type type, IReadOnlyList<Type> covering)
    {
        if (covering.Any(c => c.IsAssignableFrom(type))) return [];
        var cases = IsClosed(type) ? ClosedCases(type) : [];
        return cases.Count == 0 ? [type.Name] : cases.SelectMany(c => ClosedMissing(c, covering));
    }

    // A class can extend a closed one only where it is defined.
    private static void CheckExtends(string what, Type baseType, string space)
    {
        if (!IsClosed(baseType)) return;
        lock (MadeClosed)
        {
            if (!MadeClosed.TryGetValue(baseType, out var made))
                throw new EvalException(
                    $"{what}: {NameOf(baseType)} is a closed class, which only its own assembly can extend", default);
            if (made.Item1 != space)
                throw new EvalException(
                    $"{what}: {NameOf(baseType)} is a closed class, which only {made.Item1} can extend", default);
        }
    }

    private static void RememberClosed(Type type, Type baseType, string space, bool closed)
    {
        lock (MadeClosed)
        {
            if (closed) MadeClosed.AddOrUpdate(type, Tuple.Create(space, new System.Collections.Generic.List<Type>()));
            if (IsClosed(baseType) && MadeClosed.TryGetValue(baseType, out var made)) made.Item2.Add(type);
        }
    }

    private static CustomAttributeBuilder ClosedMarker() => new(ClosedAttributeType!.GetConstructor(Type.EmptyTypes)!, []);
}
