using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace Lispish;

internal static partial class DotNet
{
    // What a program wrote of each value of an enum that it defined, in the order of its members.
    private static readonly ConditionalWeakTable<Type, TypeValue[]> Written = [];

    /// <summary>Whether <c>defenum</c> made the type.</summary>
    public static bool IsDefinedEnum(Type type) => Written.TryGetValue(type, out _);

    /// <summary>Whether <c>defenum</c> or <c>defexception</c> made the type, which is found by the name it was given.</summary>
    public static bool IsDefinedByName(Type type) => IsDefinedEnum(type) || DefinedExceptions.TryGetValue(type, out _);

    /// <summary>The member that a value of <c>defenum</c> makes: <c>:one-for-one</c> makes <c>OneForOne</c>.</summary>
    public static string MemberNameOf(string keyword) => string.Concat(
        keyword.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>
    /// Whether two keywords name the same member of an enum, which is found whatever the case of its letters and wherever
    /// its hyphens are.
    /// </summary>
    public static bool SameMember(string first, string second) =>
        string.Equals(MemberNameOf(first), MemberNameOf(second), StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether two values are keywords that name the same member of an enum.</summary>
    public static bool SameMember(SExprBase first, SExprBase second) =>
        first is KeywordValue one && second is KeywordValue other && SameMember(one.Name, other.Name);

    /// <summary>Makes an enum of the values, each a keyword, and gives the key it is found by.</summary>
    public static string DefineEnum(AssemblyLoadContext context, string? space, string name, TypeValue[] values)
    {
        var assembly = new NewAssembly(context, space, name, TypeAttributes.Public, enumOf: typeof(int), numbered: false);
        for (var i = 0; i < values.Length; i++)
            assembly.Enum.DefineLiteral(MemberNameOf(((KeywordValue)values[i].Value).Name), i);

        var type = assembly.Load();
        Written.AddOrUpdate(type, values);
        return assembly.Publish(type);
    }

    /// <summary>Whether the enum is one that a <c>defenum</c> made.</summary>
    public static bool IsDeclaredEnum(Type type) => type.IsEnum && Written.TryGetValue(type, out _);

    /// <summary>The values of an enum as they are written, each with what was said of it.</summary>
    public static IReadOnlyList<TypeValue> EnumValues(Type type) => Written.TryGetValue(type, out var written)
        ? written
        : [.. Enum.GetNames(type).Select(n => new TypeValue(new KeywordValue(n)))];

    private static string KeywordOf(Enum value, string member) =>
        Written.TryGetValue(value.GetType(), out var written)
            ? ((KeywordValue)written[Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture)].Value).Name
            : member;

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
        return !char.IsAsciiDigit(names[0][0]) && names[0][0] != '-'
            ? $"#{{{string.Join(' ', names.Select(n => ":" + n))}}}"
            : null;
    }
}
