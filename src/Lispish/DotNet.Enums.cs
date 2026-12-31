using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace Lispish;

internal static partial class DotNet
{
    // What a program wrote of each value of an enum that it defined, in the order of its members.
    private static readonly ConditionalWeakTable<Type, TypeValue[]> Written = [];

    /// <summary>The member that a value of <c>defenum</c> makes: <c>:one-for-one</c> makes <c>OneForOne</c>.</summary>
    public static string MemberNameOf(string keyword) => string.Concat(
        keyword.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>Makes an enum of the values, each a keyword, and gives the key it is found by.</summary>
    public static string DefineEnum(string? space, string name, TypeValue[] values, bool collectible)
    {
        // A module of its own, so that a name can be defined again.
        var module = AssemblyBuilder
            .DefineDynamicAssembly(new AssemblyName(DefinedAssemblyName), collectible ? AssemblyBuilderAccess.RunAndCollect : AssemblyBuilderAccess.Run)
            .DefineDynamicModule(DefinedAssemblyName);
        var builder = module.DefineEnum(space is null ? name : $"{space}.{name}", TypeAttributes.Public, typeof(int));
        for (var i = 0; i < values.Length; i++)
            builder.DefineLiteral(MemberNameOf(((KeywordValue)values[i].Value).Name), i);

        var type = builder.CreateType();
        Written.AddOrUpdate(type, values);
        var key = $"{name}#{Interlocked.Increment(ref _definitions)}";
        Types[key] = type;
        return key;
    }

    /// <summary>The values of an enum as they are written, each with what was said of it.</summary>
    public static IReadOnlyList<TypeValue> EnumValues(Type type) => Written.TryGetValue(type, out var written)
        ? written
        : [.. Enum.GetNames(type).Select(n => new TypeValue(new KeywordValue(KeywordOf(n))))];

    private static string KeywordOf(string member) => WordBoundary().Replace(member, "-").ToLowerInvariant();

    private static string KeywordOf(Enum value, string member) =>
        Written.TryGetValue(value.GetType(), out var written)
            ? ((KeywordValue)written[Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture)].Value).Name
            : KeywordOf(member);

    /// <summary>
    /// An enum's value as a keyword, or as a set of them for one of a <c>[Flags]</c> enum that is several; null where no
    /// member stands for it.
    /// </summary>
    public static string? EnumSyntax(Enum value)
    {
        var type = value.GetType();
        if (Enum.GetName(type, value) is { } member) return ":" + KeywordOf(value, member);
        if (!type.IsDefined(typeof(FlagsAttribute), inherit: false)) return null;

        // As .NET writes it, which is null-like digits where a bit has no name.
        var names = value.ToString().Split(", ");
        return Enum.TryParse(type, names[0], out _) && !char.IsAsciiDigit(names[0][0]) && names[0][0] != '-'
            ? $"#{{{string.Join(' ', names.Select(n => ":" + KeywordOf(n)))}}}"
            : null;
    }
}
