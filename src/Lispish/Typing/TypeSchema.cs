using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>What was read from a <see cref="LispishTypeAttribute"/>, or why it could not be.</summary>
/// <param name="Value">What it says, or null where there is no attribute or it cannot be read.</param>
/// <param name="Problem">Why it cannot be read, or null.</param>
internal sealed record SchemaRead<T>(T? Value, string? Problem = null) where T : class;

/// <summary>
/// Writes a declaration or a type as the data of a <see cref="LispishTypeAttribute"/>, and reads it back. A type is
/// written as a program writes it, but for three forms: <c>(%net name index argument...)</c> is a .NET type,
/// <c>(%ref index name argument...)</c> a declared one, and <c>(%as text type)</c> a type that is shown as something
/// other than what it is checked as.
/// </summary>
internal static class TypeSchema
{
    // Weakly, as the types of a disposed evaluator are unloaded.
    private static readonly ConditionalWeakTable<Type, SchemaRead<TypeDef>> Declarations = new();

    /// <summary>The attribute that declares <paramref name="definition"/> on the type made for it.</summary>
    /// <param name="definition">What is declared.</param>
    /// <param name="classOf">The .NET type of another declaration, or null where it has none yet.</param>
    public static CustomAttributeBuilder Declare(TypeDef definition, Func<TypeDef, Type?> classOf)
    {
        var writer = new Writer(definition, classOf);
        var head = $"{definition.Kind.ToString().ToLowerInvariant()} {Text(definition.Module)} {Text(definition.Name)}";
        if (definition.Kind == TypeDefKind.Sum)
            head += $" [{string.Join(' ', definition.Parameters.Select(Text))}]";
        var body = definition.Kind switch
        {
            TypeDefKind.Choice => definition.Members.Select(writer.Write),
            TypeDefKind.Record => Fields(definition.Cases[0].Fields, writer),
            _ => definition.Cases.Select(c => $"({string.Join(' ', Fields(c.Fields, writer).Prepend(Text(c.Name)))}"
                + (c.As is null ? ")" : $" :as {writer.Write(c.As)})"))
        };
        return writer.Attribute($"({string.Join(' ', body.Prepend(head))})");
    }

    /// <summary>The attribute for a member of a type, or null where the carrier says all there is to say.</summary>
    public static CustomAttributeBuilder? Member(TypeExpr type, TypeDef? within, Func<TypeDef, Type?> classOf)
    {
        if (type is NamedType { Arguments.Count: 0, Declared: null } plain && plain.ToString() == plain.Name && CarrierSaysAll(plain.Name))
            return null;
        var writer = new Writer(within, classOf);
        return writer.Attribute(writer.Write(type));
    }

    // A .NET type's name is its carrier's, and so are those of the built-in types that have one of their own.
    private static bool CarrierSaysAll(string name) => !BuiltInType.All.TryGetValue(name, out var built)
        || built.Carrier is { } carrier && carrier != typeof(object) && carrier.Name == name;

    private static IEnumerable<string> Fields(IReadOnlyList<TypeField> fields, Writer writer) =>
        fields.Select(f => $"({Text(f.Name)} {writer.Write(f.Type)})");

    private static string Text(string value) => new StringValue(value).ToSyntax();

    private sealed class Writer(TypeDef? self, Func<TypeDef, Type?> classOf)
    {
        private readonly System.Collections.Generic.List<Type> _types = [];

        public CustomAttributeBuilder Attribute(string schema) => new(
            typeof(LispishTypeAttribute).GetConstructors()[0],
            [LispishTypeAttribute.CurrentVersion, schema, _types.ToArray()]);

        private int Index(Type type)
        {
            var at = _types.IndexOf(type);
            if (at >= 0) return at;
            _types.Add(type);
            return _types.Count - 1;
        }

        public string Write(TypeExpr type)
        {
            if (type.Declared is { Definition.Kind: not TypeDefKind.Choice } use) return Reference(type, use);
            if (type is DeclaredType declared) return Applied(Text(declared.Name), declared.Arguments);
            var written = Spelled(type);
            // A name that deftype gave, or the declaration that a choice is of, is how it is shown.
            return type.ToString() == type.WorkedOut ? written : $"(%as {Text(type.ToString())} {written})";
        }

        private string Reference(TypeExpr type, TypeDefUse use)
        {
            var name = use.CaseName ?? use.Definition.Name;
            var arguments = type is DeclaredType declared ? declared.Arguments : use.Arguments;
            var index = !use.Definition.Equals(self) && classOf(use.Definition) is { } made ? Index(made) : -1;
            var plain = index < 0
                ? Applied(Text(name), arguments)
                : $"(%ref {string.Join(' ', arguments.Select(Write).Prepend(Text(name)).Prepend($"{index}"))})";
            var shown = type.ToString();
            var spelled = arguments.Count == 0 ? name : $"({string.Join(' ', arguments.Select(a => a.ToString()).Prepend(name))})";
            return shown == spelled ? plain : $"(%as {Text(shown)} {plain})";
        }

        // A declaration by its name, which is all there is of one that has no class to refer to.
        private string Applied(string name, IReadOnlyList<TypeExpr> arguments) =>
            $"(%ref {string.Join(' ', arguments.Select(Write).Prepend(name).Prepend("-1"))})";

        private string Spelled(TypeExpr type) => type switch
        {
            NamedType named => Named(named),
            UnionType union => List("or", union.Choices),
            IntersectionType all => List("and", all.All),
            TupleType tuple => List("Tuple", tuple.Items),
            ShapeType shape => Shape(shape),
            FunctionType function => Function(function),
            BoundedType bounded => Bounded(bounded),
            // A test is data here: what is read is checked as the type it narrows.
            WhereType where => $"(%as {Text(where.WorkedOut)} {Write(where.Type)})",
            _ => type.WorkedOut
        };

        private string List(string head, IEnumerable<TypeExpr> items) =>
            $"({string.Join(' ', items.Select(Write).Prepend(head))})";

        private string Named(NamedType named)
        {
            // The columns of a frame are written where no other shape may be open, or keyed by a string.
            if (named is { Name: "Frame" or "Plan", Arguments: [ShapeType columns] })
                return $"({named.Name} {Shape(columns)})";
            if (named.Name == "nil" || BuiltInType.All.ContainsKey(named.Name))
                return named.Arguments.Count == 0 ? named.Name : List(named.Name, named.Arguments);
            var found = DotNet.TryFindType(named.Name, out var type) && !type.Assembly.IsDynamic ? Index(type) : -1;
            return $"(%net {string.Join(' ', named.Arguments.Select(Write).Prepend($"{found}").Prepend(Text(named.Name)))})";
        }

        private string Shape(ShapeType shape)
        {
            var entries = shape.Entries.Select(e =>
                $"{ShapeType.KeySpelled(e.Key)} {(e.Optional ? $"(Optional {Write(e.Type)})" : Write(e.Type))}");
            var written = $"{{{string.Join(' ', entries)}}}";
            return shape.Open ? $"(open {written})" : written;
        }

        private string Function(FunctionType function)
        {
            var parameters = function.Parameters.Select(Write);
            if (function.Rest is not null) parameters = parameters.Append($"& {Write(function.Rest)}");
            if (function.Keys is not null) parameters = parameters.Append($"&key {Write(function.Keys)}");
            return $"(fn [{string.Join(' ', parameters)}] {Write(function.Result)})";
        }

        private string Bounded(BoundedType bounded)
        {
            var bounds = bounded.Bounds.Select(b => $":{b.Name}{string.Concat(b.Values.Select(v => " " + v.ToSyntax()))}");
            var inner = Write(bounded.Type);
            // Bounds are written after a type's name and what it is applied to, whatever name deftype gave it.
            if (bounded.Type is NamedType { Declared: null } named && BuiltInType.All.ContainsKey(named.Name))
            {
                var head = string.Join(' ', named.Arguments.Select(Write).Prepend(named.Name));
                var written = $"({string.Join(' ', bounds.Prepend(head))})";
                return bounded.Type.ToString() == bounded.Type.WorkedOut ? written : $"(%as {Text(bounded.WorkedOut)} {written})";
            }

            return $"(%bounded {inner} {string.Join(' ', bounds)})";
        }
    }

    /// <summary>
    /// The declaration that a .NET type carries, by its own attribute or, for a case of a sum, by its base class's.
    /// </summary>
    public static SchemaRead<TypeDef> Declaration(Type type)
    {
        if (Declarations.TryGetValue(type, out var known)) return known;
        LispishTypeAttribute? attribute;
        try
        {
            attribute = type.GetCustomAttribute<LispishTypeAttribute>(inherit: false);
        }
        catch (Exception e) when (e is TypeLoadException or IOException or CustomAttributeFormatException or BadImageFormatException)
        {
            return Keep(type, new(null, $"the LispishType attribute of {type.Name} cannot be read: {e.Message}"));
        }

        if (attribute is null)
            return Keep(type, type.BaseType is { } parent && parent != typeof(object) && parent != typeof(ValueType)
                && Declaration(parent) is { Value.Kind: TypeDefKind.Sum } sum
                    ? sum
                    : new(null));

        if (attribute.Version != LispishTypeAttribute.CurrentVersion) return Keep(type, Unknown(type.Name, attribute.Version));
        try
        {
            if (ReadDeclaration(Parsed(attribute.Schema), attribute.Types) is not { } definition)
                return Keep(type, new(null, $"the LispishType attribute of {type.Name} declares no kind of type that is known"));
            // Kept before its types are read, as they may lead back to it.
            var read = Keep(type, new(definition));
            _ = definition.Kind == TypeDefKind.Choice ? definition.Members.Count : definition.Cases.Count;
            return read;
        }
        catch (Exception e) when (Broken(e))
        {
            Declarations.Remove(type);
            return Keep(type, new(null, $"the LispishType attribute of {type.Name} has a broken schema: {e.Message}"));
        }
    }

    /// <summary>
    /// The type that a parameter, property or return is declared to hold, or the carrier where nothing is declared or it
    /// cannot be read.
    /// </summary>
    public static (TypeExpr Type, string? Problem) OfMember(ICustomAttributeProvider member, Type carrier)
    {
        var plain = new NamedType(carrier.FullName ?? carrier.Name);
        try
        {
            if (member.GetCustomAttributes(typeof(LispishTypeAttribute), inherit: false) is not [LispishTypeAttribute attribute, ..])
                return (plain, null);
            if (attribute.Version != LispishTypeAttribute.CurrentVersion)
                return (plain, Unknown(Named(member), attribute.Version).Problem);
            return (ReadType(Parsed(attribute.Schema), new(attribute.Types, null, [])), null);
        }
        catch (Exception e) when (Broken(e))
        {
            return (plain, $"the LispishType attribute of {Named(member)} cannot be read: {e.Message}");
        }
    }

    private static string Named(ICustomAttributeProvider member) => member switch
    {
        ParameterInfo parameter => $"{parameter.Name} of {parameter.Member.DeclaringType?.Name}.{parameter.Member.Name}",
        MemberInfo of => $"{of.DeclaringType?.Name}.{of.Name}",
        _ => "a member"
    };

    private static bool Broken(Exception e) => e is EvalException or ParseException or InvalidCastException
        or IndexOutOfRangeException or ArgumentException or InvalidOperationException or TypeLoadException or IOException
        or CustomAttributeFormatException or BadImageFormatException;

    private static SchemaRead<TypeDef> Unknown(string name, int version) => new(null,
        $"the LispishType attribute of {name} is of version {version}, and this Lispish reads version "
        + $"{LispishTypeAttribute.CurrentVersion}, so {name} is taken as the .NET type it is");

    private static SchemaRead<TypeDef> Keep(Type type, SchemaRead<TypeDef> read)
    {
        Declarations.AddOrUpdate(type, read);
        return read;
    }

    private static SExprBase Parsed(string schema) => Parser.ParseAll(schema).Single();

    private static string String(SExprBase written) => ((StringValue)written).Value;

    private static TypeDef? ReadDeclaration(SExprBase schema, Type[] types)
    {
        var items = ((List)schema).ToArray();
        var kind = ((Symbol)items[0]).Name;
        var (module, name) = (String(items[1]), String(items[2]));
        TypeDef? made = null;
        switch (kind)
        {
            case "record":
                return made = TypeDef.Record(module, name, () => ReadFields(items.Skip(3), new(types, made, [])));
            case "choice":
                return made = TypeDef.Choice(module, name, () => [.. items.Skip(3).Select(i => ReadType(i, new(types, made, [])))]);
            case "sum":
                string[] parameters = [.. ((VectorValue)items[3]).Items.Select(String)];
                var cases = items.Skip(4).Select(i => ((List)i).ToArray()).ToArray();
                var names = cases.Select(c => String(c[0])).ToArray();
                return made = TypeDef.Sum(module, name, parameters, () =>
                {
                    var context = new Context(types, made, names);
                    return [.. cases.Select(c =>
                    {
                        var fields = c.Skip(1).TakeWhile(f => f is not KeywordValue).ToArray();
                        var instance = c.Length > fields.Length + 1 ? ReadType(c[^1], context) : null;
                        return new TypeCase(String(c[0]), ReadFields(fields, context), instance);
                    })];
                });
            default:
                return null;
        }
    }

    private static IReadOnlyList<TypeField> ReadFields(IEnumerable<SExprBase> written, Context context) =>
        [.. written.Select(f => (List)f).Select(f => new TypeField(String(f[0]), ReadType(f[1], context)))];

    private sealed record Context(Type[] Types, TypeDef? Self, IReadOnlyList<string> Cases);

    // What TypeSyntax does not read is taken out first, and given to it by a name.
    private static TypeExpr ReadType(SExprBase written, Context context)
    {
        var taken = new System.Collections.Generic.List<TypeExpr>();

        SExprBase Take(SExprBase code)
        {
            switch (code)
            {
                case List { IsEmpty: false, First: Symbol { Name: "%bounded" } } list:
                    var bounded = list.ToArray();
                    taken.Add(new BoundedType(ReadType(bounded[1], context), Bounds(bounded[2..])));
                    return new Symbol($"%{taken.Count - 1}");
                case List { IsEmpty: false, First: Symbol { Name: "%as" or "%net" or "%ref" } head } list:
                    var items = list.ToArray();
                    taken.Add(head.Name switch
                    {
                        "%as" => ReadType(items[2], context).Named(String(items[1])),
                        "%net" => new NamedType(String(items[1]), [.. items.Skip(3).Select(i => ReadType(i, context))]),
                        _ => Referred(((IntValue)items[1]).Value, String(items[2]),
                            [.. items.Skip(3).Select(i => ReadType(i, context))], context)
                    });
                    return new Symbol($"%{taken.Count - 1}");
                case List list:
                    return BindingList.Build([.. list.Select(Take)], list.Position);
                case VectorValue vector:
                    return new VectorValue([.. vector.Items.Select(Take)]);
                case MapValue map:
                    return map with { Items = map.Items.ToImmutableDictionary(e => e.Key, e => Take(e.Value), map.Items.KeyComparer) };
                default:
                    return code;
            }
        }

        return TypeSyntax.Read(Take(written), symbol => symbol.Name.StartsWith('%')
            ? int.TryParse(symbol.Name.AsSpan(1), out var at) && at < taken.Count
                ? taken[at]
                : throw new ArgumentException($"{symbol.Name} is not a type")
            : context.Self is { } self && self.Parameters.Contains(symbol.Name) ? new TypeVariable(symbol.Name)
            : BuiltInType.All.ContainsKey(symbol.Name) || symbol.Name == "nil" ? new NamedType(symbol.Name)
            : new TypeVariable(symbol.Name));
    }

    private static Bound[] Bounds(SExprBase[] written)
    {
        var found = new System.Collections.Generic.List<Bound>();
        for (var i = 0; i < written.Length;)
        {
            var name = ((KeywordValue)written[i++]).Name;
            var values = written.Skip(i).TakeWhile(v => v is not KeywordValue).ToArray();
            i += values.Length;
            found.Add(new(name, values));
        }

        return [.. found];
    }

    private static TypeExpr Referred(long index, string name, TypeExpr[] arguments, Context context)
    {
        var definition = index >= 0 ? Declaration(context.Types[index]).Value
            : context.Self is { } self && (self.Name == name || context.Cases.Contains(name)) ? self
            : null;
        if (definition is null) return new NamedType(name, arguments);
        if (definition.Kind == TypeDefKind.Sum && name != definition.Name) return definition.Reference(name);
        var reference = definition.Reference();
        if (reference is not GenericType open) return reference;
        return open.Apply(arguments);
    }
}
