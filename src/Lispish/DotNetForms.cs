using System.Reflection;

namespace Lispish;

/// <summary>
/// The forms for working with .NET from outside: making and converting objects, events, imports and reflection. They are
/// an extension of the evaluator: they reach it only through the members of <see cref="EvalContext"/>, and take nothing
/// else of it, which a test holds them to. The forms that make .NET types (<c>defclass</c> and the like) are the
/// language's own, as they are part of how it defines things.
/// </summary>
internal static class DotNetForms
{
    public static Dictionary<string, Evaluator.SpecialForm> Reflection => new()
    {
        ["reflect"] = new("(reflect type [:static|:instance|:all] [option...])", "Lists the public properties, fields, events and methods of a .NET type.", "type") { Evaluate = static (context, form) => Step.Value(Reflect(context, form)), CheckNames = static form => Evaluator.CheckOptionNames(form.Rest.Rest, "reflect", "static", "instance", "all"), Parts = [FormPart.Data("type"), CoreFormParts.Value("[option...]")], Arity = new(1, int.MaxValue, "type") },
        ["namespaces"] = new("(namespaces [namespace] [:recursive] [option...])", "Lists the .NET namespaces directly inside one, or the top level ones.") { Evaluate = static (context, form) => Step.Value(Namespaces(context, form)), CheckNames = static form => Evaluator.CheckOptionNames(form.Rest.IsEmpty || form.Rest.First is KeywordValue ? form.Rest : form.Rest.Rest, "namespaces", "recursive"), Parts = [CoreFormParts.NameOrValue("[namespace]"), CoreFormParts.Value("[option...]")], Arity = Evaluator.Arity.Unchecked },
        ["types"] = new("(types namespace [:recursive] [option...])", "Lists the public types in a .NET namespace, leaving out those nested in other types.") { Evaluate = static (context, form) => Step.Value(Types(context, form)), CheckNames = static form => Evaluator.CheckOptionNames(form.Rest.Rest, "types", "recursive"), Parts = [CoreFormParts.NameOrValue("namespace"), CoreFormParts.Value("[option...]")], Arity = new(1, int.MaxValue, "namespace") }
    };

    public static Dictionary<string, Evaluator.SpecialForm> Construction => new()
    {
        ["new"] = new("(new Type argument...)", "Makes a .NET object.", "Type") { Evaluate = static (context, form) => Step.Value(New(context, form)), Example = "(new System.Text.StringBuilder \"a\")", WrittenParts = ["Type", "type"], Fits = static f => f.Length >= 2 && f[1] is Symbol, Parts = [FormPart.Data("type"), CoreFormParts.Argument("[argument...]")] }
    };

    public static Dictionary<string, Evaluator.SpecialForm> Events => new()
    {
        ["add!"] = new("(add! event handler)", "Adds a handler to a .NET event, written as Type:Event or (.Event object).") { Evaluate = static (context, form) => Step.Value(ChangeEvent(context, form, add: true)), WrittenParts = ["event", "handler"], Parts = [CoreFormParts.Place("event"), CoreFormParts.Value("handler")] },
        ["remove!"] = new("(remove! event handler)", "Removes a handler from a .NET event, written as Type:Event or (.Event object).") { Evaluate = static (context, form) => Step.Value(ChangeEvent(context, form, add: false)), WrittenParts = ["event", "handler"], Parts = [CoreFormParts.Place("event"), CoreFormParts.Value("handler")] }
    };

    public static Dictionary<string, Evaluator.SpecialForm> Casts => new()
    {
        ["cast"] = new("(cast Type value)", "Converts the value to the .NET type, and fails if it can't be.", "Type") { Evaluate = static (context, form) => Step.Value(DotNet.ToLispish(Cast(context, form).Value)), WrittenParts = ["Type", "type", "value"], Parts = [FormPart.Data("type"), CoreFormParts.Value("value")] },
        ["as"] = new("(as Type value)", "Gives the value if it is already the .NET type, or can be passed as one unchanged, and otherwise nil.", "Type") { Evaluate = static (context, form) => Step.Value(DotNet.ToLispish(Cast(context, form).Value)), WrittenParts = ["Type", "type", "value"], Parts = [FormPart.Data("type"), CoreFormParts.Value("value")] },
        ["typeof"] = new("(typeof Type)", "Gives the .NET type, to be passed to a function such as instance?.", "Type") { Evaluate = static (context, form) => Step.Value(TypeOf(context, form)), WrittenParts = ["Type", "type"], Parts = [FormPart.Data("type")] }
    };

    public static Dictionary<string, Evaluator.SpecialForm> Imports => new()
    {
        ["import"] = new("(import Type :as Name), (import Namespace) or (import (Namespace Type...))", "Lets Name be written for a .NET type, or the extension methods of a namespace be called, or each type of a list be written by its name.", "Type") { Evaluate = static (context, form) => Step.Value(Import(context, form)), Parts = [FormPart.Data("[type or namespace...]")], Arity = new(1, int.MaxValue, "type or namespace") }
    };

    // (new Type argument...) makes a .NET object.
    private static SExprBase New(EvalContext context, List list)
    {
        if (list.Count < 2 || list[1] is not Symbol { Package: null } name)
            throw context.Misshapen("new expects (new Type argument...)", list,
                list.Count >= 2 ? list[1] : null, list.Count >= 2 ? "this is not a type" : null,
                list.Count >= 2 && list[1] is List { IsEmpty: false, First: Symbol generic } genericForm
                    ? $"Write a generic type with angle brackets: {generic.ToSyntax()}<{string.Join(", ", genericForm.Rest.Select(t => t.ToSyntax()))}>."
                    : null);

        if (name.Name is "Type" or "type" && !DotNet.TryFindType(context.ExpandAliases(name.Name, name), out _))
            throw context.BadForm("new expects (new Type argument...)", list);
        var type = context.FindType(name);
        // A loop, as a delegate made of a method of the context is felt where objects are made often.
        var args = new SExprBase[list.Count - 2];
        var next = 0;
        foreach (var argument in list.Rest.Rest) args[next++] = context.EvalArgument(argument);
        try
        {
            return DotNet.Construct(type, args);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(list.Position);
        }
    }

    // (cast Type value) converts the value, and fails if it can't be. (as Type value) gives nil if the value isn't
    // already one, or can't be passed as one unchanged. The evaluator also asks for it where one is written as an
    // argument of a .NET member, to know the type the member is to be given.
    internal static TypedValue Cast(EvalContext context, List form)
    {
        var how = ((Symbol)form.First).Name;
        if (form.Count != 3 || form[1] is not Symbol { Package: null } name)
            throw context.BadForm($"{how} expects ({how} Type value)", form,
                form.Count == 3 ? form[1] : null, form.Count == 3 ? "this is not a type" : null);

        var type = context.FindType(name, forPattern: true);
        var value = context.Eval(form[2]);
        try
        {
            var done = how == "cast"
                ? DotNet.TryCast(value, type, out var result)
                : DotNet.TryAs(value, type, out result);
            if (done) return new TypedValue(result, type);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }

        if (how == "cast")
            throw new EvalException($"cast: cannot cast {value.ToSyntax()} to {DotNet.NameOf(type)}", form.Position);

        // There is no Nullable of these, so there is nothing for as to give.
        if (type == typeof(void) || type.IsByRefLike) throw NoNil(form, type, value);

        // Nothing of a value type can be null, so what as gives is of the nullable type, as it would be in C#.
        return new TypedValue(null, type.IsValueType && Nullable.GetUnderlyingType(type) is null
            ? typeof(Nullable<>).MakeGenericType(type)
            : type);
    }

    private static EvalException NoNil(List form, Type type, SExprBase value)
    {
        var typeName = DotNet.NameOf(type);
        if (type == typeof(void))
            return new EvalException($"as: {typeName} has no values", Placed(form[1], form))
            {
                Explain = _ => new Diagnostic("Type with no values")
                {
                    Primary = new Label(default, $"no value is a {typeName}"),
                    Hint = "Write the type that you want the value as, such as (as System.String value)."
                }
            };

        return new EvalException(
            $"as: {value.ToSyntax()} is not a {typeName}, and as cannot give nil for a ref struct", Placed(form[2], form))
        {
            Explain = at => new Diagnostic("Type mismatch")
            {
                Primary = new Label(default, $"this is {Blame.Describe(value)}"),
                Secondary = form[1].Position.IsKnown && form[1].Position != at
                    ? [new Label(form[1].Position, "a ref struct, which cannot be nil")]
                    : [],
                Text = $"as gives nil for a value that is not of the type. {typeName} is a ref struct, which cannot be nil.",
                Hint = DotNet.IsSpan(type)
                    ? $"Give an array of {DotNet.NameOf(type.GetGenericArguments()[0])}"
                        + (type == typeof(ReadOnlySpan<char>) ? " or a String." : ".")
                    : $"Take out the as: no Lispish value is a {typeName}."
            }
        };
    }

    private static SourcePosition Placed(SExprBase part, List form) =>
        part.Position.IsKnown ? part.Position : form.Position;

    // (typeof Type) is the System.Type that the name stands for in the current scope.
    private static SExprBase TypeOf(EvalContext context, List form)
    {
        if (form.Count != 2 || form[1] is not Symbol { Package: null } name)
            throw context.BadForm("typeof expects (typeof Type)", form);
        return new DotNetObject(context.FindType(name, forPattern: true));
    }

    // (add! event handler) and (remove! event handler), where the event is written as Type:Event or (.Event object).
    private static SExprBase ChangeEvent(EvalContext context, List list, bool add)
    {
        var form = add ? "add!" : "remove!";
        string Usage() => $"{form} expects ({form} event handler), where an event is Type:Event or (.Event object)";
        if (list.Count != 3) throw context.BadForm(Usage(), list);

        try
        {
            switch (context.ReadMemberPlace(list[1], list.Position))
            {
                case ObjectMember(var member, var arguments):
                    DotNet.ChangeEvent(member, arguments, context.Eval(list[2]), add);
                    break;
                case StaticMember(var member):
                    DotNet.ChangeStaticEvent(member, context.Eval(list[2]), add);
                    break;
                case NilMember:
                    break;
                default:
                    throw context.Misshapen(Usage(), list, list[1], "this is not an event",
                        add ? "add! subscribes to a .NET event, as in (add! button.Click handler). To add to a set or a map, use conj."
                            : "remove! takes a handler off a .NET event. To remove from a set, use disj.");
            }
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(list.Position);
        }

        return NilValue.Instance;
    }

    // (import Type :as Name) lets Name be written for the .NET type. (import Namespace) lets .Name call the extension
    // methods in the namespace.
    private static SExprBase Import(EvalContext context, List list)
    {
        const string usage = "import expects (import Type :as Name), (import Namespace) or (import (Namespace Type...))";
        if (list.Count == 2 && list[1] is List { Count: >= 2, First: Symbol { Package: null } group } members)
            return ImportTypes(context, group, members.Rest, usage);

        if (list.Count == 2 && list[1] is Symbol { Package: null } space)
        {
            if (DotNet.Children(space.Name).Count == 0) throw NotANamespace(context, space, list, usage);
            context.ImportNamespace(space.Name);
            return space;
        }

        if (list.Count != 4 || list[1] is not Symbol { Package: null } type
            || list[2] is not KeywordValue { Name: "as" }
            || list[3] is not Symbol { Package: null } alias || alias.Name.AsSpan().ContainsAny('.', '<'))
            throw new EvalException(usage, list.Position);

        var name = context.ExpandAliasesOrHere(type);
        DotNet.FindType(name, type.Position);
        context.DefineAlias(alias.Name, name);
        return alias;
    }

    // (import X), where X is not a namespace.
    private static EvalException NotANamespace(EvalContext context, Symbol written, List form, string usage)
    {
        var full = context.ExpandAliasesOrHere(written);
        var isType = DotNet.TryFindType(full, out _);
        return new EvalException(isType ? usage : $"Unknown .NET namespace: {written.Name}", form.Position)
        {
            Explain = _ =>
            {
                var label = new Label(Placed(written, form), isType ? "this is a type" : "no namespace has this name");
                var shortName = full.Split('<')[0].Split('.')[^1];
                return new Diagnostic(isType ? "Not a namespace" : "Unknown namespace")
                {
                    Primary = label,
                    Hint = isType
                        ? $"To write a short name for the type, use :as, as in (import {full} :as {shortName})."
                        : "Write the whole name of a namespace, such as (import System.Linq)."
                };
            }
        };
    }

    // (import (Namespace Type...)) gives each type the name it has in the namespace, as Clojure's import does. A generic
    // type is imported open, so List stands for List<> and List<Todo> can be written.
    private static List ImportTypes(EvalContext context, Symbol space, List names, string usage)
    {
        var imported = new System.Collections.Generic.List<SExprBase>();
        foreach (var item in names)
        {
            if (item is not Symbol { Package: null } name || name.Name.AsSpan().ContainsAny('.', '<'))
                throw new EvalException(usage, item.Position);

            var full = $"{context.ExpandAliasesOrHere(space)}.{name.Name}";
            var found = new[] { "", "<>", "<,>", "<,,>", "<,,,>" }.Select(suffix => full + suffix)
                .FirstOrDefault(candidate => DotNet.TryFindType(candidate, out _));
            if (found is null) throw new EvalException($"Unknown .NET type: {full}", name.Position);
            context.DefineAlias(name.Name, found);
            imported.Add(name);
        }

        return new List(imported.ToArray());
    }

    // (reflect type [:static|:instance|:all] [option...]) lists the type's public properties, fields, events and methods.
    private static List Reflect(EvalContext context, List list)
    {
        const string usage = "reflect expects (reflect type option...)";
        if (list.Count < 2 || list[1] is not Symbol { Package: null } name)
            throw context.Misshapen(usage, list);

        var options = context.ReadOptions(list.Rest.Rest, "reflect", "static", "instance", "all");
        var flags = BindingFlags.Public;
        if (options.Flags.Contains("instance") || options.Flags.Contains("all")) flags |= BindingFlags.Instance;
        if (options.Flags.Count == 0 || options.Flags.Contains("static") || options.Flags.Contains("all"))
            flags |= BindingFlags.Static;

        var type = DotNet.FindType(context.ExpandAliasesOrHere(name), name.Position);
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
        return new List(options.Apply(members, m => m.Values[0].ToSyntax()));
    }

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

    // (namespaces [namespace] [:recursive] [option...]) lists the namespaces directly inside one, or the top level ones.
    private static List Namespaces(EvalContext context, List list)
    {
        var rest = list.Rest;
        string? parent = null;
        if (!rest.IsEmpty && rest.First is not KeywordValue)
        {
            parent = NamespaceArgument(context, rest.First, "namespaces expects (namespaces [namespace] option...)");
            rest = rest.Rest;
        }

        var options = context.ReadOptions(rest, "namespaces", "recursive");
        var recursive = options.Flags.Contains("recursive");
        var all = DotNet.Namespaces();
        if (parent is not null && !all.Contains(parent))
            throw new EvalException($"Unknown .NET namespace: {parent}", list.Position);

        var prefix = parent is null ? "" : parent + ".";
        var found = all
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.Length > prefix.Length
                && (recursive || n.IndexOf('.', prefix.Length) < 0))
            .Order(StringComparer.Ordinal)
            .Select(n => new Symbol(n));
        return new List(options.Apply(found, n => n.Name));
    }

    // (types namespace [:recursive] [option...]) lists the public types in a namespace, leaving out those nested in other types.
    private static List Types(EvalContext context, List list)
    {
        const string usage = "types expects (types namespace option...)";
        if (list.Count < 2) throw context.Misshapen(usage, list);

        var name = NamespaceArgument(context, list[1], usage);
        var options = context.ReadOptions(list.Rest.Rest, "types", "recursive");
        var recursive = options.Flags.Contains("recursive");
        if (!DotNet.Namespaces().Contains(name))
            throw new EvalException($"Unknown .NET namespace: {name}", list.Position);

        var record = context.LanguageType("dotnet-type");
        var found = DotNet.PublicTypes()
            .Where(t => t.Namespace == name || recursive && t.Namespace?.StartsWith(name + ".", StringComparison.Ordinal) == true)
            .OrderBy(DotNet.NameOfDefinition, StringComparer.Ordinal)
            .Select(t => Describe(record, t));
        return new List(options.Apply(found, t => t.Values[0].ToSyntax()));
    }

    // A namespace is written as it is, or computed by a call such as (first (namespaces System)).
    private static string NamespaceArgument(EvalContext context, SExprBase argument, string usage)
    {
        var value = argument is List { IsEmpty: false } ? context.Eval(argument) : argument;
        return value is Symbol { Package: null } symbol ? symbol.Name : throw new EvalException(usage, argument.Position);
    }

    private static RecordValue Describe(RecordType record, Type type)
    {
        var kind = type.IsEnum ? "enum"
            : type.IsValueType ? "struct"
            : type.IsInterface ? "interface"
            : type.IsSubclassOf(typeof(MulticastDelegate)) ? "delegate"
            : "class";
        var full = DotNet.NameOfDefinition(type);
        var space = type.Namespace!;
        return new RecordValue(record,
            [new Symbol(full[(space.Length + 1)..]), new Symbol(space), new KeywordValue(kind)]);
    }

    // Such as #<class System.Text.Encoding>.
    internal static string PrintType(RecordValue type) =>
        $"#<{((KeywordValue)type.Values[2]).Name} {type.Values[1].ToSyntax()}.{type.Values[0].ToSyntax()}>";
}
