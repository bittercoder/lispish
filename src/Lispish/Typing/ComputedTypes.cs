namespace Lispish;

// Pick, Omit, Merge, Partial, Get and KeysOf: types worked out from the keys of a shape. Each is worked out as it is
// read, so that the rest of the type system only sees the result, which remembers how it was written.
internal static class ComputedTypes
{
    public static readonly string[] Operators = ["Pick", "Omit", "Merge", "Partial", "Get", "KeysOf"];

    // A computed type whose shape cannot be told where it was read, such as a name that only running knows.
    internal sealed class Uncomputed(SExprBase written) : TypeExpr
    {
        public SExprBase Written { get; } = written;

        private protected override string Spelled() => Written.ToSyntax();

        private protected override bool SameParts(TypeExpr other) =>
            other is Uncomputed uncomputed && Written.Equals(uncomputed.Written);

        private protected override int Hash() => Written.ToSyntax().GetHashCode(StringComparison.Ordinal);
    }

    /// <summary>Whether a computed type is written anywhere in the type.</summary>
    public static bool IsIn(SExprBase written) => TypeSyntax.Holds(written, part =>
        part is List { IsEmpty: false, First: Symbol head } && (Operators.Contains(head.Name) || head.Name == MatchType.Word));

    /// <summary>The signature with its computed types worked out, now that more names are known.</summary>
    public static CallSignature Resolve(CallSignature signature, Lazy<Func<Symbol, TypeExpr>> named)
    {
        if (!signature.Parameters.Any(p => Waits(p.Type)) && !Waits(signature.Result)) return signature;
        var resolved = signature.With(signature.AsWritten.Select(p =>
            Waits(p.Type) ? p.Retyped(Resolve(p.Type!, named.Value)) : p));
        return signature.Result is { } result ? resolved.Returning(Resolve(result, named.Value)) : resolved;
    }

    private static bool Waits(TypeExpr? type) => type switch
    {
        Uncomputed or RecordStaticType => true,
        NamedType named => IsApplied(named) || named.Arguments.Any(Waits),
        UnionType union => union.Choices.Any(Waits),
        IntersectionType all => all.All.Any(Waits),
        _ => false
    };

    // A name of the program's applied to types, which may turn out to be a match-type.
    private static bool IsApplied(NamedType named) => named.Arguments.Count > 0 && !BuiltInType.All.ContainsKey(named.Name);

    private static TypeExpr Resolve(TypeExpr type, Func<Symbol, TypeExpr> named)
    {
        switch (type)
        {
            case Uncomputed uncomputed:
                try
                {
                    return TypeSyntax.Read(uncomputed.Written, named);
                }
                catch (EvalException)
                {
                    // Said where the type is checked.
                    return type;
                }
            case NamedType applied when IsApplied(applied):
                try
                {
                    return TypeSyntax.Read(Parser.ParseAll(applied.ToString())[0], named);
                }
                catch (Exception e) when (e is EvalException or ParseException)
                {
                    return type;
                }
            case NamedType applied when Waits(applied):
                return new NamedType(applied.Name, [.. applied.Arguments.Select(a => Resolve(a, named))]);
            case UnionType union when Waits(union):
                return new UnionType([.. union.Choices.Select(c => Resolve(c, named))]);
            case IntersectionType all when Waits(all):
                return Intersection.Again([.. all.All.Select(c => Resolve(c, named))]);
            default:
                return type;
        }
    }

    public static TypeExpr Read(Symbol head, List list, Func<SExprBase, TypeExpr> read, bool running)
    {
        var name = head.Name;
        var rest = list.Rest.ToArray();
        CheckCount(name, list, rest.Length);
        var shapes = new System.Collections.Generic.List<ShapeType>();
        foreach (var written in name == "Merge" ? rest : rest[..1])
        {
            var type = read(written);
            if (ShapeOf(type) is { } shape) shapes.Add(shape);
            else if (!running && MayBeShape(type)) return new Uncomputed(list);
            else throw NoShape(name, written, type, list);
        }

        var first = shapes[0];
        TypeExpr worked = name switch
        {
            "Pick" => new ShapeType([.. Keys(name, first, rest[1..], list)]),
            "Omit" => Without(first, Keys(name, first, rest[1..], list)),
            "Partial" => new ShapeType([.. first.Entries.Select(e => e with { Optional = true })]),
            "Merge" => shapes.Aggregate(Merged),
            "Get" => Held(Keys(name, first, rest[1..], list)[0]),
            _ => KeysOf(first, list)
        };
        return worked.Computed(list.ToSyntax());
    }

    /// <summary>The keys of a type that computed types can be asked of; null for any other.</summary>
    public static ShapeType? ShapeOf(TypeExpr type) => type switch
    {
        ShapeType shape => shape,
        RecordStaticType record => FieldsOf(record),
        DeclaredType { Record: { } record } => new ShapeType([.. record.Fields.Select((field, i) =>
            new ShapeEntry(field, i < record.Types.Length && record.Types[i] is { } declared ? declared.Type : TypeExpr.Any))]),
        _ => null
    };

    // A record whose fields are computed from itself has none yet while they are being read.
    private static ShapeType? FieldsOf(RecordStaticType record)
    {
        try
        {
            return new ShapeType([.. record.Fields.Select(f => new ShapeEntry(f.Name, f.Type))]);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static bool MayBeShape(TypeExpr type) => type switch
    {
        Uncomputed => true,
        NamedType named => named.Name == "Any" || !BuiltInType.All.ContainsKey(named.Name),
        _ => false
    };

    private static void CheckCount(string name, List list, int count)
    {
        var (fits, hint) = name switch
        {
            "Pick" or "Omit" => (count >= 2, $"{name} takes a shape and then keys, as in ({name} Order :id :total)."),
            "Get" => (count == 2, "Get takes a shape and one key, as in (Get Order :total)."),
            "Merge" => (count >= 2, "Merge takes two shapes or more, as in (Merge Order {:paid Boolean})."),
            _ => (count == 1, $"{name} takes one shape, as in ({name} Order).")
        };
        if (!fits) throw TypeSyntax.Wrong(list, hint);
    }

    private static ShapeEntry[] Keys(string name, ShapeType shape, SExprBase[] written, List list)
    {
        var found = new System.Collections.Generic.List<ShapeEntry>();
        foreach (var item in written)
        {
            if (item is not KeywordValue key)
                throw TypeSyntax.Wrong(list, $"Write each key as a keyword, as in ({name} Order :id).");
            if (shape.Entries.FirstOrDefault(e => e.Key == key.Name) is not { } entry)
            {
                throw NoKey(name, shape, key, list);
            }

            if (!found.Contains(entry)) found.Add(entry);
        }

        return [.. found];
    }

    private static ValuesType KeysOf(ShapeType shape, List list)
    {
        if (shape.Entries.Count == 0)
        {
            throw Said("KeysOf: the shape has no keys", list.Position, "this has no keys",
                "Give KeysOf a shape with one key or more.");
        }

        return new ValuesType(open: false, [.. shape.Entries.Select(e => new TypeValue(new KeywordValue(e.Key)))]);
    }

    private static ShapeType Without(ShapeType shape, ShapeEntry[] left) =>
        new([.. shape.Entries.Where(e => !left.Contains(e))]);

    // What comes later wins, but where it may be left out, what was there before may remain.
    private static ShapeType Merged(ShapeType under, ShapeType over)
    {
        var entries = under.Entries.ToList();
        foreach (var entry in over.Entries)
        {
            var at = entries.FindIndex(e => e.Key == entry.Key);
            if (at < 0) entries.Add(entry);
            else
                entries[at] = entry.Optional && !entry.Type.Equals(entries[at].Type)
                    ? new ShapeEntry(entry.Key, new UnionType(entries[at].Type, entry.Type), entries[at].Optional)
                    : entry with { Optional = entry.Optional && entries[at].Optional };
        }

        return new ShapeType([.. entries]);
    }

    private static TypeExpr Held(ShapeEntry entry) =>
        !entry.Optional || Admit.Accepts(NilValue.Instance, entry.Type)
            ? entry.Type
            : new UnionType(entry.Type, TypeExpr.Nil);

    private static EvalException NoShape(string name, SExprBase written, TypeExpr type, List list)
    {
        var shown = written.ToSyntax();
        if (type is TypeVariable)
            return Said($"{name} cannot take the keys of {shown}, which is a type variable", list.Position,
                "its keys are not known", $"Write the shape in place of {shown}.");
        return Said($"{name} takes the keys of a shape, and {shown} has none",
            written.Position.IsKnown ? written.Position : list.Position,
            type.ToString() == shown ? "this has no keys" : $"this is {type}, which has no keys",
            "Write a shape such as {:id Integer}, a name that deftype gave to one, or a record.");
    }

    private static EvalException NoKey(string name, ShapeType shape, KeywordValue key, List list)
    {
        var at = key.Position.IsKnown ? key.Position : list.Position;
        var known = shape.Entries.Select(e => e.Key).ToList();
        return new EvalException($"{name}: the shape has no key :{key.Name}", at)
        {
            Explain = _ =>
            {
                var near = Suggest.Similar(key.Name, known).Select(k => ":" + k).ToList();
                return new Diagnostic("Unknown key")
                {
                    Primary = new Label(default, "the shape has no such key"),
                    Hint = Suggest.DidYouMean(near)
                        ?? (known.Count == 0 ? "The shape has no keys." : $"Its keys are {Suggest.Join([.. known.Select(k => ":" + k)], "and")}."),
                    Fixes = key.Position.IsKnown ? FixEdits.Renames(key.Position, ":" + key.Name, near) : []
                };
            }
        };
    }

    private static EvalException Said(string message, SourcePosition at, string label, string hint) => new(message, at)
    {
        Explain = _ => new Diagnostic("Bad type") { Primary = new Label(default, label), Hint = hint }
    };
}
