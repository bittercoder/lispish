using System.Reflection;
using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (reflect type [:static|:instance|:all] [option...]) lists the type's public properties, fields, events and methods.
/// </summary>
internal sealed class ReflectForm() : BuiltInForm("reflect")
{
    protected override Evaluator.SpecialForm Describe() => new("(reflect type [:static|:instance|:all] [option...])", "Lists the public properties, fields, events and methods of a .NET type. With none of :static, :instance or :all, lists the static ones.", "type")
    {
        CheckStatically = static (context, form) => Check(context, form),
        CheckNames = static form => Evaluator.CheckOptionNames(form.Rest.Rest, "reflect", "static", "instance", "all"),
        Parts = [FormPart.Data("type"), P.Value("[option...]")],
        Arity = new(1, int.MaxValue, "type")
    };

    public override Step Evaluate(EvalContext context, List list)
    {
        var name = Check(context, list);

        var options = context.ReadOptions(list.Rest.Rest, "reflect", "static", "instance", "all");
        var flags = BindingFlags.Public;
        if (options.Flags.Contains("instance") || options.Flags.Contains("all")) flags |= BindingFlags.Instance;
        if (options.Flags.Count == 0 || options.Flags.Contains("static") || options.Flags.Contains("all"))
            flags |= BindingFlags.Static;

        var type = context.FindType(name);
        var record = context.LanguageType("dotnet-member");
        var members = type.GetMembers(flags | BindingFlags.FlattenHierarchy)
            // Every type inherits Object's static Equals and ReferenceEquals, which would only be noise.
            .Where(m => !(m is MethodInfo { IsStatic: true } && m.DeclaringType == typeof(object) && type != typeof(object)))
            .Select(m => Describe(record, m))
            .OfType<RecordValue>()
            .OrderBy(m => IsMethod(m))
            .ThenBy(m => m.Values[0].ToSyntax(), StringComparer.Ordinal)
            .ThenBy(m => ((List)m.Values[3]).Count)
            .ThenBy(m => m.ToSyntax(), StringComparer.Ordinal);
        return Step.Value(new List(options.Apply(members, m => m.Values[0].ToSyntax())));
    }

    private static Symbol Check(EvalContext context, List list) =>
        list.Count >= 2 && list[1] is Symbol { Package: null } name
            ? name
            : throw context.Misshapen("reflect expects (reflect type option...)", list);

    // Null for members that are not listed: constructors, nested types, indexers, and the methods that
    // implement properties and operators.
    private static RecordValue? Describe(RecordType record, MemberInfo member) => member switch
    {
        FieldInfo { IsSpecialName: false } f => Member(record, f.Name, "field", f.IsStatic, [], f.FieldType),
        PropertyInfo p when p.GetIndexParameters().Length == 0 =>
            Member(record, p.Name, "property", p.GetAccessors()[0].IsStatic, [], p.PropertyType),
        EventInfo e => Member(record, e.Name, "event", e.AddMethod!.IsStatic, [], e.EventHandlerType!),
        MethodInfo { IsSpecialName: false } m =>
            Member(record, m.Name, "method", m.IsStatic, m.GetParameters(), m.ReturnType),
        _ => null
    };

    private static RecordValue Member(
        RecordType record, string name, string kind, bool isStatic, ParameterInfo[] parameters, Type returns)
    {
        var described = parameters.Select(DescribeParameter).ToArray();
        return new RecordValue(record,
        [
            new Symbol(name), new KeywordValue(kind), isStatic ? BooleanValue.True : BooleanValue.False,
            new List(described), new Symbol(DotNet.NameOf(returns))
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
    internal static string PrintMember(RecordValue member)
    {
        var name = member.Values[0].ToSyntax();
        var signature = IsMethod(member)
            ? "(" + string.Join(" ",
                ((List)member.Values[3]).Select(p => PrintParameter((List)p)).Prepend(name)) + ")"
            : name;
        var scope = Evaluator.IsTruthy(member.Values[2]) ? "" : "instance ";
        var kind = ((KeywordValue)member.Values[1]).Name;
        return $"#<{scope}{kind} {signature} {member.Values[4].ToSyntax()}>";
    }
}
