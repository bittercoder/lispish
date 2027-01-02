using System.Text.RegularExpressions;

namespace Lispish;

// Reads a type as a program writes it, and the ":type T" that ends an annotated parameter.
internal static class TypeSyntax
{
    internal static readonly string[] Operators = ["or", "and", "one-of", "suggest", "where", "Integer", "Number", "String", "List", "Vector", "Set", "LazySeq", "Array", "Seq", "Map", "MutableDictionary", "Atom", "TRef", "Task", "Pid", "Tuple", "fn", "Optional",
        .. ComputedTypes.Operators, MatchType.Word, MatchArg.Word];

    public static bool IsTypeKeyword(SExprBase item) => item is KeywordValue { Name: "type" };

    /// <summary>Whether this is written as (... :type T), or stops at the :type.</summary>
    public static bool IsAnnotated(SExprBase parameter) => parameter is List { Count: >= 2 } list
        && (IsTypeKeyword(list[list.Count - 1]) || OptionsEnd(list) is var end && end >= 3 && IsTypeKeyword(list[end - 2]));

    // Where (name :type T option value...) stops being the name and its type.
    private static int OptionsEnd(List list)
    {
        var end = list.Count;
        while (end > 3)
            if (Admission.IsOption(list[end - 1])) end--;
            else if (Admission.IsOption(list[end - 2])) end -= 2;
            else break;
        return end;
    }

    /// <summary>Where the :type of an annotated parameter is.</summary>
    internal static int TypeAt(SExprBase[] annotated) => OptionsEnd(new List(annotated)) - 2;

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
        if (!IsTypeKeyword(items[^1])) items = items[..OptionsEnd(annotated)];
        if (IsTypeKeyword(items[^1]))
            throw Bad($"expected a type after :type, in {annotated.ToSyntax()}", items[^1].Position,
                "no type follows this", "Write the type after it, as in (name :type String).");
        var rest = items[..^2];
        return (rest.Length == 1 ? rest[0] : BindingList.Build(rest, annotated.Position), items[^1]);
    }

    // What is known where a type is read. Without constraints, an unknown one is taken as it is written; with report,
    // a mistake in the use of one is said and the constraint left out.
    private sealed record Naming(Func<Symbol, TypeExpr> Named, Func<string, Constraint?>? Constraints, Action<EvalException>? Report);

    /// <summary>
    /// The type that is written. <paramref name="named"/> says what a name means where it is written, without which a name
    /// is taken as it stands, and <paramref name="constraints"/> which constraint of the program's own a keyword names.
    /// </summary>
    public static TypeExpr Read(SExprBase written, Func<Symbol, TypeExpr>? named = null,
        Func<string, Constraint?>? constraints = null, Action<EvalException>? report = null) =>
        Read(written, new Naming(named ?? (symbol => new NamedType(Canonical(symbol.Name))), constraints, report));

    private static TypeExpr Read(SExprBase written, Naming naming)
    {
        var named = naming.Named;
        switch (written)
        {
            case NilValue:
                return TypeExpr.Nil;
            case Symbol symbol when NullableOf(symbol) is { } held:
                return TypeSubstitution.Union([Read(held, naming), TypeExpr.Nil]);
            case Symbol symbol:
                return named(symbol) switch
                {
                    GenericType open => open.Apply([]),
                    ServerType server => throw Bad($"{symbol.Name} is a server, not a type", symbol.Position,
                        "this is a server", $"Write (Pid {server}) for a process that runs it."),
                    var meant => meant
                };
            case MapValue map:
                return Shape(map, naming);
            case List { IsEmpty: false, First: Symbol head } list:
                var rest = list.Rest.ToArray();
                if (head.Name == "or")
                    return rest.Length >= 2
                        ? new UnionType([.. rest.Select(c => Read(c, naming))])
                        : throw Wrong(list, "or takes two types or more, as in (or String nil).");
                if (head.Name == "and")
                {
                    if (rest.Length < 2)
                        throw Wrong(list, "and takes two types or more, as in (and {:id Integer} {:name String}).");
                    return Intersection.Of(list, [.. rest.Select(c => Read(c, naming))]);
                }

                if (head.Name == "where")
                    return rest is [var of, var test, StringValue description]
                        ? new WhereType(Read(of, naming), test, description.Value)
                        : throw Wrong(list, "where takes a type, a test and a description, as in (where Integer even? \"an even number\").");
                if (head.Name == "Tuple")
                    return new TupleType([.. rest.Select(c => Read(c, naming))]);
                if (head.Name == "fn")
                    return Function(list, rest, naming);
                if (head.Name == "Fn" && Meant(naming.Named, head) is null or NamedType { Name: "Fn", Arguments.Count: 0, Declared: null })
                    throw Capitalised(head, list);
                if (head.Name == "Optional")
                    throw Bad("Optional is written for a key of a shape", head.Position, "no key of a shape holds this",
                        "Write (or T nil) for a value that may be nil.");
                if (ComputedTypes.Operators.Contains(head.Name))
                    return ComputedTypes.Read(head, list, c => Read(c, naming), running: naming.Constraints is not null);
                if (head.Name == MatchType.Word)
                    return MatchType.Read(list, (c, variables) => Read(c, variables.Count == 0
                        ? naming
                        : naming with { Named = s => variables.Contains(s.Name) ? new TypeVariable(s.Name) : naming.Named(s) }));
                if (head.Name == MatchArg.Word)
                    return MatchArg.Read(list, c => Read(c, naming));
                if (head.Name is "one-of" or "suggest")
                    return Values(head.Name, list, rest);
                if (head.Name is "Frame" or "Plan")
                    return Framed(head, list, rest, naming);
                if (head.Name is "Integer" or "Number" or "String")
                    return Bounded(named(head), list, rest, naming);
                if (head.Name is "List" or "Vector" or "Set" or "LazySeq" or "Array" or "Seq" or "Map")
                    return Applied(head, list, rest, naming);
                if (head.Name == "Pid" && rest is not [] && IsBuiltInHolder(naming.Named, head))
                    return Served(list, rest, naming);
                if ((IsHolder(head.Name) || head.Name == DictionaryTypes.Name) && rest is not [] && IsBuiltInHolder(naming.Named, head))
                    return Applied(head, list, rest, naming);
                // The type of lispish.stm's queue, by whatever name the module is required as.
                if (rest is not [] && IsQueue(naming.Named, head))
                    return rest is [var queued]
                        ? new NamedType(QueueValue.TypeName, Read(queued, naming))
                        : throw Bad($"{head.Name} takes one type", head.Position, "this takes one type",
                            $"Write the type that the queue holds, as in ({head.Name} String).");
                // A constraint of the program's own may narrow any other type.
                if (rest is [KeywordValue, ..] && (char.IsUpper(head.Name[0]) || head.Name.Contains('.')))
                    return Bounded(named(head), list, rest, naming);
                if (AppliedTo(head, rest, naming) is { } applied) return applied;
                var near = Suggest.Similar(head.Name, Operators).ToList();
                throw Bad($"unknown type operator {head.Name}", head.Position, "this is not a type operator",
                    Suggest.DidYouMean(near) ?? $"A type in brackets starts with one of {Suggest.Join(Operators)}.");
            default:
                throw Bad($"expected a type, got {written.ToSyntax()}", written.Position, "this is not a type",
                    "Write the name of a type, such as String or Integer.");
        }
    }

    private const string ServerExample = "Write the name of a server that defserver defines, as in (Pid counter).";

    internal static EvalException NoServer(Symbol name) =>
        Bad($"no server is named {name.Name}", name.Position, "no server has this name", ServerExample);

    // (Pid name), where the name is a server's.
    private static NamedType Served(List list, SExprBase[] rest, Naming naming)
    {
        if (rest is not [Symbol name]) throw Wrong(list, ServerExample);
        // With no place of its own, so that a reader does not report it as a type that is not there.
        var meant = Meant(name with { Position = default }, naming)
            ?? throw NoServer(name);

        // A name that nothing can tell of, as where the file that defines it is not read, says nothing of the pid. A
        // reader that looks no name up gives it back as it was written.
        return meant is ServerType || IsAsWritten(meant, name) ? new NamedType("Pid", meant)
            : meant.Equals(TypeExpr.Any) ? new NamedType("Pid")
            : throw Bad($"{name.Name} is not a server", name.Position, "this is not a server", ServerExample);
    }

    // What a name means, or null where it means nothing.
    private static TypeExpr? Meant(Symbol name, Naming naming)
    {
        try
        {
            return naming.Named(name);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    private static bool IsAsWritten(TypeExpr meant, Symbol name) =>
        meant is NamedType { Arguments.Count: 0, Declared: null } plain && plain.Name == name.Name
        && !BuiltInType.All.ContainsKey(Canonical(name.Name)) && !DotNet.TryFindType(name.Name, out _);

    // The T of T?, Nullable<T> or System.Nullable<T>, or null where the name is none of these.
    internal static Symbol? NullableOf(Symbol written)
    {
        var name = written.Name;
        var held = name.Length > 1 && name[^1] == '?' ? name[..^1]
            : TypeNames.TrySplitGeneric(name, out var definition, out var arguments)
              && definition is "Nullable<>" or "System.Nullable<>" ? arguments[0]
            : null;
        return held is null ? null : new Symbol(held) { Position = written.Position };
    }

    private static bool IsHolder(string head) => head is "Atom" or "TRef" or "Task";

    private static bool IsQueue(Func<Symbol, TypeExpr> named, Symbol head) =>
        Meant(named, head) is NamedType { Name: QueueValue.TypeName, Arguments.Count: 0, Declared: null };

    // A program's own type may have one of these names, and then the name is that.
    private static bool IsBuiltInHolder(Func<Symbol, TypeExpr> named, Symbol head) =>
        Meant(named, head) is NamedType { Arguments.Count: 0 } meant && (meant.Name == head.Name || meant.Name == TypeNames.Task);

    // What a name is of as a type, if it is of any.
    private static TypeExpr? Meant(Func<Symbol, TypeExpr> named, Symbol head)
    {
        try
        {
            return named(head);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    // (Name T...), where the name is of a type with variables; null if it is not one.
    private static TypeExpr? AppliedTo(Symbol head, SExprBase[] rest, Naming naming)
    {
        if (Meant(head, naming) is not { } meant) return null;

        TypeExpr[] Arguments() => [.. rest.Select(r => Read(r, naming))];
        // The only case of a generic union, named as the union is, is held by its record, as check reads it. Applied to
        // types, the name is the union's.
        if (rest.Length > 0 && meant is DeclaredType
            {
                IsRecord: true,
                Declared: { CaseName: null, Arguments.Count: 0, Definition: { Kind: TypeDefKind.Sum, Parameters.Count: > 0 } sum }
            })
            meant = sum.Reference();
        if (meant is GenericType open)
            return rest.Length == open.Variables.Count
                ? open.Apply(Arguments())
                : throw Bad($"{head.Name} takes {open.Variables.Count} type{(open.Variables.Count == 1 ? "" : "s")}, got {rest.Length}",
                    head.Position, "the wrong number of types",
                    $"Write ({head.Name} {string.Join(' ', open.Variables)}), with a type in place of each.");
        // One that only the program knows, as where it is read without what it requires, is taken as it stands.
        var known = meant.Equals(TypeExpr.Any) || meant is NamedType plain && plain.Name == head.Name;
        return known && rest.Length > 0 && !BuiltInType.All.ContainsKey(Canonical(head.Name)) && (head.Name.Split('/')[^1] is [>= 'A' and <= 'Z', ..] || Evaluator.IsNotedGeneric(head.Name))
            ? new NamedType(head.Name, Arguments())
            : null;
    }

    // (Frame columns), where the columns are a shape, (open shape), or the name of a record or a shape.
    private static TypeExpr Framed(Symbol head, List list, SExprBase[] rest, Naming naming)
    {
        var example = $"Write the columns and their types, as in ({head.Name} {{:units Int64}}), or the name of a record.";
        if (rest is not [var written]) throw Wrong(list, example);
        if (written is List { IsEmpty: false, First: Symbol { Name: "open" } } wrapped)
        {
            if (wrapped is not { Count: 2 } || wrapped[1] is not MapValue more) throw Wrong(list, example);
            return new NamedType(head.Name, new ShapeType([.. Shape(more, naming, columns: true).Entries]) { Open = true });
        }
        var columns = written is MapValue map ? Shape(map, naming, columns: true) : Read(written, naming);
        // What only the program knows is taken as it stands.
        var known = columns is ShapeType or DeclaredType or TypeVariable
                    || columns is NamedType { Arguments.Count: 0 } named && !BuiltInType.All.ContainsKey(named.Name)
                    || columns.Equals(TypeExpr.Any);
        return known ? new NamedType(head.Name, columns) : throw Wrong(list, example);
    }

    // In the order the keys are written, which a map does not keep.
    private static ShapeType Shape(MapValue map, Naming naming, bool columns = false)
    {
        var entries = map.Items
            .OrderBy(e => (e.Key.Position.Line, e.Key.Position.Column))
            .ThenBy(e => e.Key.ToSyntax(), StringComparer.Ordinal)
            .Select(e =>
            {
                var name = e.Key switch
                {
                    KeywordValue keyword => keyword.Name,
                    StringValue text when columns => text.Value,
                    _ => null
                };
                if (name is null)
                    throw Bad($"a key of a shape is a keyword, got {e.Key.ToSyntax()}", e.Key.Position, "this is not a keyword",
                        "Write the key as a keyword and then its type, as in {:city String}.");
                return e.Value is List { First: Symbol { Name: "Optional" } } list
                    ? list.Count == 2 ? new ShapeEntry(name, Read(list[1], naming), Optional: true)
                        : throw Wrong(list, "Optional takes one type, as in (Optional String).")
                    : new ShapeEntry(name, Read(e.Value, naming));
            });
        return new ShapeType([.. entries]);
    }

    private static EvalException Capitalised(Symbol head, List list)
    {
        const string Label = "a function type is written with a lowercase fn";
        var whole = list.Count == 3 && BindingList.Items(list[1]) is not null;
        var corrected = whole ? new List([new Symbol("fn"), .. list.Rest]).ToSyntax() : "(fn [Integer] Integer)";
        return new EvalException($"{list.ToSyntax()} is not a type: {Label}", head.Position)
        {
            Explain = _ => new Diagnostic("Bad type")
            {
                Primary = new Label(default, Label),
                Hint = whole ? $"Write {corrected}."
                    : $"Write the parameter types in square brackets and then the result, as in {corrected}.",
                Fixes = whole ? [.. FixEdits.Renames(head.Position, head.Name, ["fn"])] : []
            }
        };
    }

    // (fn [A B & C] R), with &key and a shape for the named arguments.
    private static FunctionType Function(List list, SExprBase[] rest, Naming naming)
    {
        const string Example = "Write the parameter types in square brackets and then the result, as in (fn [String] Boolean).";
        if (rest is not [var written, var result] || BindingList.Items(written)?.ToArray() is not { } items)
            throw Wrong(list, Example);
        var parameters = new System.Collections.Generic.List<TypeExpr>();
        TypeExpr? more = null;
        ShapeType? keys = null;
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i] is Symbol { Name: "&" } && i + 1 < items.Length) more = Read(items[++i], naming);
            else if (items[i] is Symbol { Name: "&key" } && i + 1 < items.Length && items[i + 1] is MapValue map)
            {
                keys = Shape(map, naming);
                i++;
            }
            else if (items[i] is Symbol { Name: "&" or "&key" })
                throw Wrong(list, Example);
            else parameters.Add(Read(items[i], naming));
        }

        return new FunctionType(parameters, Read(result, naming), more, keys);
    }

    /// <summary>Whether this, or anything written within it, is what is asked for.</summary>
    public static bool Holds(SExprBase written, Func<SExprBase, bool> sought) => sought(written) || written switch
    {
        List list => list.Any(item => Holds(item, sought)),
        VectorValue vector => vector.Items.Any(item => Holds(item, sought)),
        MapValue map => map.Items.Values.Any(item => Holds(item, sought)),
        _ => false
    };

    /// <summary>The type as a signature or an error writes it.</summary>
    public static string Written(SExprBase written, TypeExpr read) =>
        Holds(written, w => w is MapValue) || ComputedTypes.IsIn(written) || read.Spelling.Rule is not null ? read.ToString() : Undescribed(written).ToSyntax();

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

    private static TypeExpr Applied(Symbol head, List list, SExprBase[] rest, Naming naming)
    {
        var named = naming.Named;
        var count = rest.TakeWhile(r => r is not KeywordValue).Count();
        var wanted = Math.Max(1, BuiltInType.ArgumentCount(head.Name));
        if (count != wanted && !(count == 0 && rest.Length > 0))
            throw Wrong(list, wanted == 2 ? $"{head.Name} takes a key type and a value type, as in ({head.Name} Keyword String)."
                : $"{head.Name} takes the type of its items, as in ({head.Name} String).");
        var type = named(head) is NamedType plain && count > 0
            ? new NamedType(plain.Name, [.. rest.Take(count).Select(r => Read(r, naming))])
            : named(head);
        return count == rest.Length ? type : Bounded(type, list, rest[count..], naming);
    }

    private static TypeExpr Bounded(TypeExpr type, List list, SExprBase[] rest, Naming naming)
    {
        var bounds = new System.Collections.Generic.List<Bound>();
        for (var i = 0; i < rest.Length;)
        {
            if (rest[i] is not KeywordValue keyword) throw NotBound(list);
            var constraint = Constraint.BuiltIn(keyword.Name) ?? naming.Constraints?.Invoke(keyword.Name);
            var count = constraint?.Parameters.Count ?? rest.Skip(i + 1).TakeWhile(r => r is not KeywordValue).Count();
            var values = rest.Skip(i + 1).Take(count).ToArray();
            i += count + 1;
            try
            {
                if (constraint is null && naming.Constraints is not null) throw NotBound(list);
                bounds.Add(constraint is null ? new Bound(keyword.Name, values) : Bind(naming, constraint, type, list, keyword, values));
            }
            catch (EvalException e) when (naming.Report is not null && constraint?.IsBuiltIn != true)
            {
                naming.Report(e);
            }
        }

        if (bounds.Count(b => ClassConstraints.IsOne(b.Name)) > 1)
            throw Bad("no value is both exact and derived", list.Position, ":exact and :derived leave nothing between them",
                "Write one of :exact and :derived, or neither to take both.");
        return bounds.Count == 0 ? type : new BoundedType(type, [.. bounds]);
    }

    private static EvalException NotBound(List list) => Wrong(list,
        $"A bound is one of {Suggest.Join([.. Constraint.BuiltIns.Select(b => ":" + b.Name)])} and then its value, "
        + "as in (Integer :min 0), or a constraint that defconstraint declares.");

    // A bound is applied without being evaluated, so its values have to be written out, and to suit it.
    private static Bound Bind(Naming naming, Constraint constraint, TypeExpr type, List list, KeywordValue keyword, SExprBase[] values)
    {
        var name = ":" + keyword.Name;
        var head = Canonical(((Symbol)list.First).Name);
        // What a deftype's name stands for cannot be told where a type is read without the program.
        var stands = type is NamedType named ? named.Name : head;
        var unknown = head != "Any" && (type.Equals(TypeExpr.Any)
            || naming.Constraints is null && !BuiltInType.All.ContainsKey(stands));
        if (!unknown && !constraint.Suits(type, head))
            throw Unsuited(constraint, keyword, head);
        if (values.Length < constraint.Parameters.Count) throw Miscounted(constraint, list);
        if (constraint.IsBuiltIn && ClassConstraints.IsOne(constraint.Name))
        {
            var under = ClassConstraints.Beneath(type);
            if (ClassConstraints.Fault(constraint.Name, under, head) is var (message, label, hint))
                throw Bad(message, keyword.Position, label, hint);
            constraint = ClassConstraints.On(constraint, under);
        }

        for (var i = 0; i < values.Length; i++)
        {
            var value = values[i];
            var at = value.Position.IsKnown ? value.Position : list.Position;
            if (constraint.Name is "matches" && constraint.IsBuiltIn && value is StringValue written
                && PatternFault(written.Value) is { } fault)
                throw Bad($"{name} cannot read the pattern {written.ToSyntax()}", at, "this pattern cannot be read", fault);

            var (fits, takes, example) = constraint.IsBuiltIn
                ? BuiltInTakes(constraint.Name, value)
                : (Mismatch.IsData(value) && Admit.Accepts(value, constraint.Parameters[i].Type),
                    $"a value of type {constraint.Parameters[i].Type} for {constraint.Parameters[i].Name}", null);
            if (!fits)
                throw Bad($"{name} takes {takes}, but was given {value.ToSyntax()}", at, $"this is not {takes}",
                    example is null
                        ? $"Write the value itself after {name}."
                        : $"Write the value itself, as in {name} {example}. For one that is worked out, use where.");
        }

        return new Bound(keyword.Name, values)
        {
            Constraint = constraint,
            Test = constraint.Run is { } run
                ? new BuiltinFunction(constraint.Name, (args, _) => run(args[0], values) ? BooleanValue.True : BooleanValue.False)
                : null
        };
    }

    private static (bool Fits, string Takes, string? Example) BuiltInTakes(string name, SExprBase value) => name switch
    {
        "min" or "max" => (IsLiteral(value) && Evaluator.IsNumber(value), "a number", "10"),
        "matches" => (value is StringValue, "a pattern in a string", "\"^a\""),
        _ => (value is IntValue { Value: >= 0 } or ByteValue or BigIntValue { Value.Sign: >= 0 },
            "a whole number of 0 or more", "10")
    };

    private static EvalException Miscounted(Constraint constraint, List list)
    {
        var count = constraint.Parameters.Count;
        return Bad($":{constraint.Name} takes {count} {(count == 1 ? "value" : "values")}", list.Position,
            "a value is missing",
            $"Write {Suggest.Join(constraint.Parameters.Select(p => p.Name).ToList(), "and")} after :{constraint.Name}.");
    }

    private static EvalException Unsuited(Constraint constraint, KeywordValue keyword, string head)
    {
        var name = ":" + keyword.Name;
        var (message, hint) = keyword.Name switch
        {
            "min" or "max" when constraint.IsBuiltIn => ($"{name} bounds a number, and {head} is not one",
                $"Bound a length with :min-length or :max-length, or write {name} on Integer or Number."),
            "min-length" or "max-length" when constraint.IsBuiltIn => ($"{name} bounds a length, and {head} has none",
                $"Write {name} on String, List, Vector, Set, Map, Array or Seq, or use where."),
            "exact" or "derived" when constraint.IsBuiltIn => ($"{name} is for a class, and {head} is not one",
                $"Write {name} after the name of a class, or take it out."),
            "matches" when constraint.IsBuiltIn => ($"{name} is a pattern for a string, and {head} is not one",
                $"Write {name} on String, or use where."),
            _ => ($"{name} is a constraint on {Suggest.Join(constraint.On.Select(o => o.ToString()).ToList(), "or")}, and {head} is not one",
                $"Write {name} on {Suggest.Join(constraint.On.Select(o => o.ToString()).ToList(), "or")}, or use where.")
        };
        return Bad(message, keyword.Position, "this does not suit the type", hint);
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

    internal static EvalException Wrong(List list, string hint) =>
        Bad($"{list.ToSyntax()} is not a type", list.Position, "this is not a type", hint);

    internal static EvalException Bad(string message, SourcePosition at, string label, string hint) => new(message, at)
    {
        Explain = _ => new Diagnostic("Bad type") { Primary = new Label(default, label), Hint = hint }
    };
}
