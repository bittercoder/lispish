using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Lispish;

public sealed partial class Evaluator
{
    private RecordType _memberType = null!;

    // Members are described by records of a built-in type, so the usual accessors work on them: dotnet-member-name,
    // -kind, -static, -params and -returns. There is no constructor, as only reflect makes them.
    private void DefineReflection()
    {
        _memberType = new RecordType("dotnet-member", ["name", "kind", "static", "params", "returns"], this)
        {
            Printer = PrintMember
        };
        _global.DefineType(_memberType);
        DefineRecordPredicateAndAccessors(_memberType, _global);
    }

    internal static bool IsDotNetMember(SExprBase value) =>
        value is RecordValue record && record.Type.Printer == PrintMember;

    // (reflect type [:static|:instance|:all]) lists the type's public properties, fields and methods.
    private List EvalReflect(List list)
    {
        const string usage = "reflect expects (reflect type) or (reflect type :static|:instance|:all)";
        if (list.Count is not (2 or 3) || list[1] is not Symbol { Package: null } name)
            throw new EvalException(usage, list.Position);

        var flags = BindingFlags.Public | (list.Count == 2 ? BindingFlags.Static : list[2] switch
        {
            KeywordValue { Name: "static" } => BindingFlags.Static,
            KeywordValue { Name: "instance" } => BindingFlags.Instance,
            KeywordValue { Name: "all" } => BindingFlags.Static | BindingFlags.Instance,
            _ => throw new EvalException(usage, list.Position)
        });

        var type = DotNet.FindType(name.Name, name.Position);
        var members = type.GetMembers(flags | BindingFlags.FlattenHierarchy)
            // Every type inherits Object's static Equals and ReferenceEquals, which would only be noise.
            .Where(m => !(m is MethodInfo { IsStatic: true } && m.DeclaringType == typeof(object) && type != typeof(object)))
            .Select(Describe)
            .OfType<RecordValue>()
            .OrderBy(m => IsMethod(m))
            .ThenBy(m => m.Values[0].ToSyntax(), StringComparer.Ordinal)
            .ThenBy(m => ((List)m.Values[3]).Count)
            .ThenBy(m => m.ToSyntax(), StringComparer.Ordinal);
        return new List([..members]);
    }

    // Null for members that are not listed: constructors, events, nested types, indexers, and the methods that
    // implement properties and operators.
    private RecordValue? Describe(MemberInfo member) => member switch
    {
        FieldInfo { IsSpecialName: false } f => Member(f.Name, "field", f.IsStatic, [], f.FieldType),
        PropertyInfo p when p.GetIndexParameters().Length == 0 =>
            Member(p.Name, "property", p.GetAccessors()[0].IsStatic, [], p.PropertyType),
        MethodInfo { IsSpecialName: false } m =>
            Member(m.Name, "method", m.IsStatic, m.GetParameters(), m.ReturnType),
        _ => null
    };

    private RecordValue Member(string name, string kind, bool isStatic, ParameterInfo[] parameters, Type returns)
    {
        var described = parameters
            .Select(p => (SExprBase)new List(new Symbol(p.Name ?? "_"), new Symbol(DotNet.NameOf(p.ParameterType))))
            .ToArray();
        return new RecordValue(_memberType,
        [
            new Symbol(name), new KeywordValue(kind), Boolean(isStatic), new List(described),
            new Symbol(DotNet.NameOf(returns))
        ]);
    }

    private static bool IsMethod(RecordValue member) => member.Values[1] is KeywordValue { Name: "method" };

    // One short line, such as #<method (Max System.Int32 System.Int32) System.Int32>.
    private static string PrintMember(RecordValue member)
    {
        var name = member.Values[0].ToSyntax();
        var signature = IsMethod(member)
            ? "(" + string.Join(" ",
                ((List)member.Values[3]).Select(p => ((List)p)[1].ToSyntax()).Prepend(name)) + ")"
            : name;
        var scope = IsTruthy(member.Values[2]) ? "" : "instance ";
        var kind = ((KeywordValue)member.Values[1]).Name;
        return $"#<{scope}{kind} {signature} {member.Values[4].ToSyntax()}>";
    }
}
