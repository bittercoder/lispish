using System.Text.RegularExpressions;

namespace Lispish;

// Reads a type as a program writes it, and the ":type T" that ends an annotated parameter.
internal static class TypeSyntax
{
    private static readonly string[] BoundNames = ["min", "max", "min-length", "max-length", "matches"];

    internal static readonly string[] Operators = ["or", "one-of", "suggest", "where", "Integer", "Number", "String", "List", "Vector", "Set", "LazySeq", "Array", "Seq", "Map", "Tuple", "fn", "Optional"];

    public static bool IsTypeKeyword(SExprBase item) => item is KeywordValue { Name: "type" };

    /// <summary>Whether this is written as (... :type T), or stops at the :type.</summary>
    public static bool IsAnnotated(SExprBase parameter) => parameter is List { Count: >= 2 } list
        && (list.Count >= 3 && IsTypeKeyword(list[list.Count - 2]) || IsTypeKeyword(list[list.Count - 1]));

    /// <summary>Whether this is the typed name of (def (name :type T) value), which only looks like a signature.</summary>
    public static bool IsTypedDef(string head, SExprBase target) =>
        Evaluator.Unprefixed(head) == "def" && target is List annotated && IsAnnotated(annotated);

    /// <summary>A parameter with its type, as it is written: (name :type T), or (name default :type T).</summary>
    public static string Annotate(string name, string? fallback, string type) =>
        fallback is null ? $"({name} :type {type})" : $"({name} {fallback} :type {type})";

    /// <summary>The parameter without its annotation, and the type as written.</summary>
    public static (SExprBase Parameter, SExprBase Type) Split(List annotated)
    {
        var items = annotated.ToArray();
        if (IsTypeKeyword(items[^1]))
            throw Bad($"expected a type after :type, in {annotated.ToSyntax()}", items[^1].Position,
                "no type follows this", "Write the type after it, as in (name :type String).");
        var rest = items[..^2];
        return (rest.Length == 1 ? rest[0] : BindingList.Build(rest, annotated.Position), items[^1]);
    }

    /// <summary>
    /// The type that is written. <paramref name="named"/> says what a name means where it is written; without it, a name
    /// is taken as it stands.
    /// </summary>
    public static TypeExpr Read(SExprBase written, Func<Symbol, TypeExpr>? named = null)
    {
        named ??= symbol => new NamedType(Canonical(symbol.Name));
        switch (written)
        {
            case NilValue:
                return TypeExpr.Nil;
            case Symbol symbol:
                return named(symbol) is var meant && meant is GenericType open ? open.Apply([]) : meant;
            case MapValue map:
                return Shape(map, named);
            case List { IsEmpty: false, First: Symbol head } list:
                var rest = list.Rest.ToArray();
                if (head.Name == "or")
                    return rest.Length >= 2
                        ? new UnionType([.. rest.Select(c => Read(c, named))])
                        : throw Wrong(list, "or takes two types or more, as in (or String nil).");
                if (head.Name == "where")
                    return rest is [var of, var test, StringValue description]
                        ? new WhereType(Read(of, named), test, description.Value)
                        : throw Wrong(list, "where takes a type, a test and a description, as in (where Integer even? \"an even number\").");
                if (head.Name == "Tuple")
                    return new TupleType([.. rest.Select(c => Read(c, named))]);
                if (head.Name == "fn")
                    return Function(list, rest, named);
                if (head.Name == "Optional")
                    throw Bad("Optional is written for a key of a shape", head.Position, "no key of a shape holds this",
                        "Write (or T nil) for a value that may be nil.");
                if (head.Name is "one-of" or "suggest")
                    return Values(head.Name, list, rest);
                if (head.Name is "Integer" or "Number" or "String")
                    return Bounded(named(head), list, rest, named);
                if (head.Name is "List" or "Vector" or "Set" or "LazySeq" or "Array" or "Seq" or "Map")
                    return Applied(head, list, rest, named);
                if (AppliedTo(head, rest, named) is { } applied) return applied;
                var near = Suggest.Similar(head.Name, Operators).ToList();
                throw Bad($"unknown type operator {head.Name}", head.Position, "this is not a type operator",
                    Suggest.DidYouMean(near) ?? $"A type in brackets starts with one of {Suggest.Join(Operators)}.");
            default:
                throw Bad($"expected a type, got {written.ToSyntax()}", written.Position, "this is not a type",
                    "Write the name of a type, such as String or Integer.");
        }
    }

    // (Name T...), where the name is of a type with variables; null if it is not one.
    private static TypeExpr? AppliedTo(Symbol head, SExprBase[] rest, Func<Symbol, TypeExpr> named)
    {
        TypeExpr meant;
        try
        {
            meant = named(head);
        }
        catch (EvalException)
        {
            return null;
        }

        TypeExpr[] Arguments() => [.. rest.Select(r => Read(r, named))];
        if (meant is GenericType open)
            return rest.Length == open.Variables.Count
                ? open.Apply(Arguments())
                : throw Bad($"{head.Name} takes {open.Variables.Count} type{(open.Variables.Count == 1 ? "" : "s")}, got {rest.Length}",
                    head.Position, "the wrong number of types",
                    $"Write ({head.Name} {string.Join(' ', open.Variables)}), with a type in place of each.");
        // One that only the program knows, as where it is read without what it requires, is taken as it stands.
        var known = meant.Equals(TypeExpr.Any) || meant is NamedType plain && plain.Name == head.Name && char.IsAsciiLetterUpper(head.Name[0]);
        return known && rest.Length > 0 && !BuiltInType.All.ContainsKey(Canonical(head.Name)) && head.Name.Split('/')[^1] is [>= 'A' and <= 'Z', ..]
            ? new NamedType(head.Name, Arguments())
            : null;
    }

    // In the order the keys are written, which a map does not keep.
    private static ShapeType Shape(MapValue map, Func<Symbol, TypeExpr> named)
    {
        var entries = map.Items
            .OrderBy(e => (e.Key.Position.Line, e.Key.Position.Column))
            .ThenBy(e => e.Key.ToSyntax(), StringComparer.Ordinal)
            .Select(e =>
            {
                if (e.Key is not KeywordValue key)
                    throw Bad($"a key of a shape is a keyword, got {e.Key.ToSyntax()}", e.Key.Position, "this is not a keyword",
                        "Write the key as a keyword and then its type, as in {:city String}.");
                return e.Value is List { First: Symbol { Name: "Optional" } } list
                    ? list.Count == 2 ? new ShapeEntry(key.Name, Read(list[1], named), Optional: true)
                        : throw Wrong(list, "Optional takes one type, as in (Optional String).")
                    : new ShapeEntry(key.Name, Read(e.Value, named));
            });
        return new ShapeType([.. entries]);
    }

    // (fn [A B & C] R), with &key and a shape for the named arguments.
    private static FunctionType Function(List list, SExprBase[] rest, Func<Symbol, TypeExpr> named)
    {
        const string Example = "Write the parameter types in square brackets and then the result, as in (fn [String] Boolean).";
        if (rest is not [var written, var result] || BindingList.Items(written)?.ToArray() is not { } items)
            throw Wrong(list, Example);
        var parameters = new System.Collections.Generic.List<TypeExpr>();
        TypeExpr? more = null;
        ShapeType? keys = null;
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i] is Symbol { Name: "&" } && i + 1 < items.Length) more = Read(items[++i], named);
            else if (items[i] is Symbol { Name: "&key" } && i + 1 < items.Length && items[i + 1] is MapValue map)
            {
                keys = Shape(map, named);
                i++;
            }
            else if (items[i] is Symbol { Name: "&" or "&key" })
                throw Wrong(list, Example);
            else parameters.Add(Read(items[i], named));
        }

        return new FunctionType(parameters, Read(result, named), more, keys);
    }

    /// <summary>Whether the type that is written holds a shape, whose keys cannot be told by a map's own order.</summary>
    private static bool HoldsMap(SExprBase written) => written switch
    {
        MapValue => true,
        List list => list.Any(HoldsMap),
        VectorValue vector => vector.Items.Any(HoldsMap),
        _ => false
    };

    /// <summary>The type as a signature or an error writes it.</summary>
    public static string Written(SExprBase written, TypeExpr read) =>
        HoldsMap(written) ? read.ToString() : Undescribed(written).ToSyntax();

    /// <summary>A value written out in full, which can be judged without running anything.</summary>
    public static bool IsLiteral(SExprBase code) => code is NilValue or BooleanValue or StringValue or KeywordValue
        or CharacterValue or IntValue or BigIntValue or ByteValue or RatioValue or FloatValue or DoubleValue or DecimalValue;

    /// <summary>The type as it is written, without what is said of each value of its sets.</summary>
    public static SExprBase Undescribed(SExprBase written)
    {
        if (written is not List { IsEmpty: false, First: Symbol head } list) return written;
        var set = head.Name is "one-of" or "suggest";
        var rest = list.Rest.Select(item =>
            set && item is List { Count: 2 } pair && pair[1] is StringValue ? pair[0] : Undescribed(item));
        return new List([head, .. rest]);
    }

    private static ValuesType Values(string word, List list, SExprBase[] rest)
    {
        var values = rest.Select(item => item switch
        {
            List { Count: 2 } pair when pair[1] is StringValue said && IsLiteral(pair[0]) => new TypeValue(pair[0], said.Value),
            _ when IsLiteral(item) => new TypeValue(item),
            _ => throw Wrong(list, "A value is a keyword, string, number, character, boolean or nil, or (value \"description\").")
        }).ToArray();
        return values.Length > 0
            ? new ValuesType(word == "suggest", values)
            : throw Wrong(list, $"{word} takes the values, as in ({word} :light :dark).");
    }

    // The names C# gives to types that Lispish spells in PascalCase.
    public static string Canonical(string name) => name switch
    {
        "int" => "Int32",
        "long" => "Int64",
        "string" => "String",
        "bool" => "Boolean",
        _ => name
    };

    private static TypeExpr Applied(Symbol head, List list, SExprBase[] rest, Func<Symbol, TypeExpr> named)
    {
        var count = rest.TakeWhile(r => r is not KeywordValue).Count();
        var wanted = head.Name == "Map" ? 2 : 1;
        if (count != wanted && !(count == 0 && rest.Length > 0))
            throw Wrong(list, wanted == 2 ? "Map takes a key type and a value type, as in (Map Keyword String)."
                : $"{head.Name} takes the type of its items, as in ({head.Name} String).");
        var type = named(head) is NamedType plain && count > 0
            ? new NamedType(plain.Name, [.. rest.Take(count).Select(r => Read(r, named))])
            : named(head);
        return count == rest.Length ? type : Bounded(type, list, rest[count..], named);
    }

    private static TypeExpr Bounded(TypeExpr type, List list, SExprBase[] rest, Func<Symbol, TypeExpr> named)
    {
        var bounds = new System.Collections.Generic.List<Bound>();
        for (var i = 0; i < rest.Length; i += 2)
        {
            if (rest[i] is not KeywordValue keyword || !BoundNames.Contains(keyword.Name) || i + 1 == rest.Length)
                throw Wrong(list, $"A bound is one of {Suggest.Join([.. BoundNames.Select(b => ":" + b)])} and then its value, as in (Integer :min 0).");
            CheckBound(list, keyword, rest[i + 1]);
            bounds.Add(new Bound(keyword.Name, rest[i + 1]));
        }

        return bounds.Count == 0 ? type : new BoundedType(type, [.. bounds]);
    }

    // A bound is applied without being evaluated, so it has to be written out, and to suit what it bounds.
    private static void CheckBound(List list, KeywordValue keyword, SExprBase value)
    {
        var name = ":" + keyword.Name;
        var head = ((Symbol)list.First).Name;
        if (keyword.Name is "min" or "max" && head is not ("Integer" or "Number"))
            throw Bad($"{name} bounds a number, and {head} is not one", keyword.Position, "this does not suit the type",
                $"Bound a length with :min-length or :max-length, or write {name} on Integer or Number.");

        if (keyword.Name is "min-length" or "max-length" && head is not ("String" or "List" or "Vector" or "Set" or "Seq" or "Array" or "Map"))
            throw Bad($"{name} bounds a length, and {head} has none", keyword.Position, "this does not suit the type",
                $"Write {name} on String, List, Vector, Set, Map, Array or Seq, or use where.");
        if (keyword.Name is "matches" && head is not "String")
            throw Bad($"{name} is a pattern for a string, and {head} is not one", keyword.Position,
                "this does not suit the type", $"Write {name} on String, or use where.");
        if (keyword.Name is "matches" && value is StringValue written && PatternFault(written.Value) is { } fault)
            throw Bad($"{name} cannot read the pattern {written.ToSyntax()}",
                value.Position.IsKnown ? value.Position : list.Position, "this pattern cannot be read", fault);

        var (fits, takes, example) = keyword.Name switch
        {
            "min" or "max" => (IsLiteral(value) && Evaluator.IsNumber(value), "a number", "10"),
            "matches" => (value is StringValue, "a pattern in a string", "\"^a\""),
            _ => (value is IntValue { Value: >= 0 } or ByteValue or BigIntValue { Value.Sign: >= 0 },
                "a whole number of 0 or more", "10")
        };
        if (!fits)
            throw Bad($"{name} takes {takes}, but was given {value.ToSyntax()}",
                value.Position.IsKnown ? value.Position : list.Position, $"this is not {takes}",
                $"Write the value itself, as in {name} {example}. For one that is worked out, use where.");
    }

    // Why a pattern cannot be used, or null if it can.
    private static string? PatternFault(string pattern)
    {
        try
        {
            _ = new Regex(pattern);
            return null;
        }
        catch (ArgumentException error)
        {
            return error.Message;
        }
    }

    private static EvalException Wrong(List list, string hint) =>
        Bad($"{list.ToSyntax()} is not a type", list.Position, "this is not a type", hint);

    private static EvalException Bad(string message, SourcePosition at, string label, string hint) => new(message, at)
    {
        Explain = _ => new Diagnostic("Bad type") { Primary = new Label(default, label), Hint = hint }
    };
}
