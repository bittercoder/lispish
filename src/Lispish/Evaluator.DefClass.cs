using System.Reflection.Emit;

namespace Lispish;

// (defclass Name option... member...) makes a public .NET class that Name stands for in the current scope.
//   option: (:attributes (Attribute arg... :Property value...)...)
//   member: (property Name Type [(:attributes ...)])
//           (static Name ((parameter Type [(:attributes ...)])...) ReturnType [(:attributes ...)] body...)
// An attribute is named by its type, with or without "Attribute" on the end, in a namespace that is imported or System.
// A static method runs its body as a function, and can be called by anything that can call .NET, such as a framework
// that finds endpoints or handlers by their attributes.
public sealed partial class Evaluator
{
    private static readonly Dictionary<string, Type> BuiltinTypeNames = new()
    {
        ["string"] = typeof(string), ["int"] = typeof(int), ["long"] = typeof(long), ["bool"] = typeof(bool),
        ["double"] = typeof(double), ["float"] = typeof(float), ["decimal"] = typeof(decimal),
        ["byte"] = typeof(byte), ["char"] = typeof(char), ["short"] = typeof(short), ["object"] = typeof(object),
        ["void"] = typeof(void), ["guid"] = typeof(Guid), ["datetime"] = typeof(DateTime)
    };

    private Symbol EvalDefclass(List form, Environment env)
    {
        const string usage = "defclass expects (defclass Name option... member...)";
        if (form.Count < 2 || form[1] is not Symbol { Package: null } name) throw new EvalException(usage, form.Position);
        RequireBindable(name);
        foreach (var part in name.Name.Split('.')) RequireIdentifier(part, name, "defclass");

        var attributes = new System.Collections.Generic.List<CustomAttributeBuilder>();
        var properties = new System.Collections.Generic.List<PropertySpec>();
        var methods = new System.Collections.Generic.List<MethodSpec>();
        var taken = new HashSet<string>();

        void Claim(string member, SExprBase at)
        {
            if (!taken.Add(member)) throw new EvalException($"defclass: duplicate member: {member}", at.Position);
            RequireIdentifier(member, at as Symbol ?? name, "defclass");
        }

        foreach (var member in form.Rest.Rest)
        {
            switch (member)
            {
                case List { Count: >= 1, First: KeywordValue { Name: "attributes" } } option:
                    attributes.AddRange(ReadAttributes(option, env));
                    break;
                case List { Count: >= 3, First: Symbol { Name: "property" } } property
                    when property[1] is Symbol { Package: null } propertyName && property[2] is Symbol typeName
                        && property.Count <= 4:
                    Claim(propertyName.Name, propertyName);
                    properties.Add(new PropertySpec(propertyName.Name, ClassType(typeName, env),
                        property.Count == 4 ? ReadAttributes(property[3], env) : []));
                    break;
                case List { Count: >= 5, First: Symbol { Name: "static" } } method
                    when method[1] is Symbol { Package: null } methodName && method[2] is List parameters
                        && method[3] is Symbol returnName:
                    Claim(methodName.Name, methodName);
                    methods.Add(ReadStatic(methodName, parameters, returnName, method.Rest.Rest.Rest.Rest, env));
                    break;
                default:
                    throw new EvalException($"defclass: unknown member {member.ToSyntax()}", member.Position);
            }
        }

        try
        {
            env.DefineAlias(name.Name, DotNet.DefineClass(new ClassSpec(name.Name, env.ModuleName, attributes, properties, methods)));
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }

        return name;
    }

    private MethodSpec ReadStatic(Symbol name, List parameters, Symbol returnName, List rest, Environment env)
    {
        var specs = new System.Collections.Generic.List<ParameterSpec>();
        foreach (var parameter in parameters)
        {
            if (parameter is not List { Count: >= 2 and <= 3, First: Symbol { Package: null } parameterName } pair
                || pair[1] is not Symbol typeName)
                throw new EvalException(
                    $"defclass: a parameter is (name Type), got {parameter.ToSyntax()}", parameter.Position);
            RequireIdentifier(parameterName.Name, parameterName, "defclass");
            specs.Add(new ParameterSpec(parameterName.Name, ClassType(typeName, env),
                pair.Count == 3 ? ReadAttributes(pair[2], env) : []));
        }

        IReadOnlyList<CustomAttributeBuilder> attributes = [];
        if (!rest.IsEmpty && rest.First is List { Count: >= 1, First: KeywordValue { Name: "attributes" } } option
            && !rest.Rest.IsEmpty)
        {
            attributes = ReadAttributes(option, env);
            rest = rest.Rest;
        }

        if (rest.IsEmpty) throw new EvalException($"defclass: {name.Name} has no body", name.Position);

        SExprBase[] items =
        [
            new Symbol("lambda"), new List(specs.Select(s => (SExprBase)new Symbol(s.Name)).ToArray()), .. rest
        ];
        var lambda = new List(items) { Position = name.Position };
        return new MethodSpec(name.Name, specs, ClassType(returnName, env), attributes, this, Eval(lambda, env));
    }

    private static Type ClassType(Symbol written, Environment env)
    {
        var expanded = ExpandAliases(written.Name, written.Home ?? env);
        if (BuiltinTypeNames.TryGetValue(expanded, out var builtin)) return builtin;
        return DotNet.TryFindType(expanded, out var type)
            ? type
            : throw new EvalException($"defclass: unknown type {written.Name}", written.Position);
    }

    // (:attributes (Attribute arg... :Name value...)...), or a list of attributes where it is not written first.
    private IReadOnlyList<CustomAttributeBuilder> ReadAttributes(SExprBase option, Environment env)
    {
        if (option is not List { Count: >= 1, First: KeywordValue { Name: "attributes" } } list)
            throw new EvalException(
                $"defclass: expected (:attributes ...), got {option.ToSyntax()}", option.Position);

        var made = new System.Collections.Generic.List<CustomAttributeBuilder>();
        foreach (var attribute in list.Rest)
        {
            if (attribute is not List { Count: >= 1, First: Symbol { Package: null } written } call)
                throw new EvalException(
                    $"defclass: an attribute is (Type arg...), got {attribute.ToSyntax()}", attribute.Position);

            var type = FindAttribute(written, env)
                ?? throw new EvalException($"defclass: unknown attribute {written.Name}", written.Position);
            var positional = new System.Collections.Generic.List<SExprBase>();
            var named = new System.Collections.Generic.List<(string, SExprBase)>();
            var items = call.Rest.ToArray();
            for (var i = 0; i < items.Length; i++)
            {
                if (items[i] is KeywordValue keyword)
                {
                    if (i + 1 >= items.Length)
                        throw new EvalException($"defclass: :{keyword.Name} has no value", keyword.Position);
                    named.Add((keyword.Name, Eval(items[++i], env)));
                }
                else if (named.Count > 0)
                    throw new EvalException(
                        "defclass: an attribute's arguments come before its named values", items[i].Position);
                else positional.Add(Eval(items[i], env));
            }

            made.Add(DotNet.MakeAttribute(type, positional, named, call.Position));
        }

        return made;
    }

    private static Type? FindAttribute(Symbol written, Environment env)
    {
        var spaces = new[] { "" }.Concat(env.Imports().Select(s => s + ".")).Append("System.");
        foreach (var space in spaces)
        foreach (var name in new[] { written.Name, written.Name + "Attribute" })
            if (DotNet.TryFindType(ExpandAliases(space + name, env), out var type)
                && typeof(Attribute).IsAssignableFrom(type))
                return type;
        return null;
    }
}
