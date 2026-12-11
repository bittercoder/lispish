using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using System.Text;

namespace Lispish;

/// <summary>A .NET object that has no Lispish equivalent.</summary>
public sealed record DotNetObject(object Value) : AtomBase
{
    public override string ToSyntax()
    {
        // The object may be of a private class, so it is named by the nearest type that Lispish code could name.
        var type = Value.GetType();
        while (!type.IsVisible) type = type.BaseType!;
        return $"#<{DotNet.NameOf(type)}>";
    }
}

/// <summary>Finds .NET types and members, and turns the values they give into Lispish values.</summary>
internal static class DotNet
{
    private static readonly ConcurrentDictionary<string, Type> Types = new();

    /// <summary>
    /// Finds a public type by its full name in the loaded assemblies. Any such type may be used; this is the one
    /// place to restrict that.
    /// </summary>
    public static bool TryFindType(string name, out Type type)
    {
        if (Types.TryGetValue(name, out type!)) return true;

        // Misses are not remembered, as an assembly loaded later may have the type.
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetType(name) is not { IsVisible: true } found) continue;
            type = Types[name] = found;
            return true;
        }

        return false;
    }

    public static Type FindType(string name, SourcePosition at) =>
        TryFindType(name, out var type) ? type : throw new EvalException($"Unknown .NET type: {name}", at);

    /// <summary>Reads the static property or field that <c>Type:Member</c> names. It is read afresh every time.</summary>
    public static SExprBase ReadStatic(Symbol symbol)
    {
        var at = symbol.Position;
        if (symbol.IsInternal)
            throw new EvalException($"Non-public .NET members are not accessible: {symbol.ToSyntax()}", at);

        var type = FindType(symbol.Package!, at);
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        var members = type.GetMember(symbol.Name, flags);
        try
        {
            foreach (var member in members)
            {
                if (member is FieldInfo field) return ToLispish(field.GetValue(null));
                if (member is PropertyInfo property && property.GetIndexParameters().Length == 0)
                    return ToLispish(property.GetValue(null));
            }
        }
        catch (TargetInvocationException e) when (e.InnerException is { } inner)
        {
            throw new EvalException($"{symbol.ToSyntax()} failed: {inner.Message}", at);
        }
        catch (NotSupportedException e) // such as a property that returns a ref struct
        {
            throw new EvalException($"{symbol.ToSyntax()} failed: {e.Message}", at);
        }

        throw new EvalException(
            members.Any(m => m is MethodInfo)
                ? $"Calling .NET methods is not supported yet: {symbol.ToSyntax()}"
                : $"{symbol.Package} has no public static property or field named {symbol.Name}",
            at);
    }

    private static SExprBase ToLispish(object? value) => value switch
    {
        null => NilValue.Instance,
        // An enum is not one of the number cases, so it stays a .NET object.
        Enum => new DotNetObject(value),
        bool b => b ? BooleanValue.True : BooleanValue.False,
        string s => new StringValue(s),
        char c => Rune.TryCreate(c, out var rune) ? new CharacterValue(rune) : new DotNetObject(value),
        Rune r => new CharacterValue(r),
        byte n => new ByteValue(n),
        sbyte n => Numbers.Int(n),
        short n => Numbers.Int(n),
        ushort n => Numbers.Int(n),
        int n => Numbers.Int(n),
        uint n => Numbers.Int(n),
        long n => Numbers.Int(n),
        ulong n => Numbers.Integer(n),
        BigInteger n => Numbers.Integer(n),
        float n => new FloatValue(n),
        double n => new DoubleValue(n),
        decimal n => new DecimalValue(n),
        _ => new DotNetObject(value)
    };

    /// <summary>A type's full name as it would be written in C#.</summary>
    public static string NameOf(Type type)
    {
        if (type.IsByRef) return NameOf(type.GetElementType()!) + "&";
        if (type.IsArray) return NameOf(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        if (type.IsGenericParameter) return type.Name;

        var name = (type.FullName ?? $"{type.Namespace}.{type.Name}").Replace('+', '.');
        if (!type.IsGenericType) return name;
        var tick = name.IndexOf('`');
        if (tick >= 0) name = name[..tick];
        return name + "<" + string.Join(",", type.GetGenericArguments().Select(NameOf)) + ">";
    }
}
