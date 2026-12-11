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

    internal static bool IsDescription(SExprBase value) =>
        value is RecordValue { Type.Printer: not null };

    // (reflect type [:static|:instance|:all] [option...]) lists the type's public properties, fields, events and methods.
    private List EvalReflect(List list, Environment env)
    {
        const string usage = "reflect expects (reflect type option...)";
        if (list.Count < 2 || list[1] is not Symbol { Package: null } name)
            throw new EvalException(usage, list.Position);

        var options = ReadOptions(list.Rest.Rest, env, "reflect", "static", "instance", "all");
        var flags = BindingFlags.Public;
        if (options.Flags.Contains("instance") || options.Flags.Contains("all")) flags |= BindingFlags.Instance;
        if (options.Flags.Count == 0 || options.Flags.Contains("static") || options.Flags.Contains("all"))
            flags |= BindingFlags.Static;

        var type = DotNet.FindType(ExpandAliases(name.Name, env), name.Position);
        var members = type.GetMembers(flags | BindingFlags.FlattenHierarchy)
            // Every type inherits Object's static Equals and ReferenceEquals, which would only be noise.
            .Where(m => !(m is MethodInfo { IsStatic: true } && m.DeclaringType == typeof(object) && type != typeof(object)))
            .Select(Describe)
            .OfType<RecordValue>()
            .OrderBy(m => IsMethod(m))
            .ThenBy(m => m.Values[0].ToSyntax(), StringComparer.Ordinal)
            .ThenBy(m => ((List)m.Values[3]).Count)
            .ThenBy(m => m.ToSyntax(), StringComparer.Ordinal);
        return new List(options.Apply(members, m => m.Values[0].ToSyntax()));
    }

    // Null for members that are not listed: constructors, nested types, indexers, and the methods that
    // implement properties and operators.
    private RecordValue? Describe(MemberInfo member) => member switch
    {
        FieldInfo { IsSpecialName: false } f => Member(f.Name, "field", f.IsStatic, [], f.FieldType),
        PropertyInfo p when p.GetIndexParameters().Length == 0 =>
            Member(p.Name, "property", p.GetAccessors()[0].IsStatic, [], p.PropertyType),
        EventInfo e => Member(e.Name, "event", e.AddMethod!.IsStatic, [], e.EventHandlerType!),
        MethodInfo { IsSpecialName: false } m =>
            Member(m.Name, "method", m.IsStatic, m.GetParameters(), m.ReturnType),
        _ => null
    };

    private RecordValue Member(string name, string kind, bool isStatic, ParameterInfo[] parameters, Type returns)
    {
        var described = parameters.Select(DescribeParameter).ToArray();
        return new RecordValue(_memberType,
        [
            new Symbol(name), new KeywordValue(kind), Boolean(isStatic), new List(described),
            new Symbol(DotNet.NameOf(returns))
        ]);
    }

    // (name type), with :out, :ref or :in after it for one that is passed by reference.
    private static SExprBase DescribeParameter(ParameterInfo parameter)
    {
        var type = parameter.ParameterType;
        var mode = !type.IsByRef ? null
            : parameter is { IsOut: true, IsIn: false } ? "out"
            : parameter is { IsOut: false, IsIn: true } ? "in"
            : "ref";
        System.Collections.Generic.List<SExprBase> parts =
        [
            new Symbol(parameter.Name ?? "_"),
            new Symbol(DotNet.NameOf(mode is null ? type : type.GetElementType()!))
        ];
        if (mode is not null) parts.Add(new KeywordValue(mode));
        return new List(parts.ToArray());
    }

    // The type of a described parameter as it is printed, such as out System.Int32.
    private static string PrintParameter(List parameter) => parameter.Count > 2
        ? $"{((KeywordValue)parameter[2]).Name} {parameter[1].ToSyntax()}"
        : parameter[1].ToSyntax();

    private static bool IsMethod(RecordValue member) => member.Values[1] is KeywordValue { Name: "method" };

    // One short line, such as #<method (Max System.Int32 System.Int32) System.Int32>.
    private static string PrintMember(RecordValue member)
    {
        var name = member.Values[0].ToSyntax();
        var signature = IsMethod(member)
            ? "(" + string.Join(" ",
                ((List)member.Values[3]).Select(p => PrintParameter((List)p)).Prepend(name)) + ")"
            : name;
        var scope = IsTruthy(member.Values[2]) ? "" : "instance ";
        var kind = ((KeywordValue)member.Values[1]).Name;
        return $"#<{scope}{kind} {signature} {member.Values[4].ToSyntax()}>";
    }
}
