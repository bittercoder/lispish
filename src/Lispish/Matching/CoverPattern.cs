namespace Lispish;

/// <summary>A pattern of <c>match</c>, as far as it says which values it fits.</summary>
internal abstract record CoverPattern
{
    // Fits everything: a name or _.
    internal sealed record Wild : CoverPattern
    {
        public static readonly Wild Instance = new();
    }

    // A test that only running can answer, so it covers nothing and makes nothing else useless.
    internal sealed record Opaque : CoverPattern
    {
        public static readonly Opaque Instance = new();
    }

    // What the reader cannot tell the meaning of, such as a pattern of the program's own that has not run.
    internal sealed record Unreadable : CoverPattern
    {
        public static readonly Unreadable Instance = new();
    }

    internal sealed record Con(CoverCtor Ctor, IReadOnlyList<CoverPattern> Args) : CoverPattern;

    // (Type name), and with properties, which cover nothing.
    // Takes says which members of a choice fit, where the type alone does not tell, as with a protocol.
    internal sealed record OfType(
        string Name, TypeExpr Type, CoverPattern Inner, bool HasProperties, Func<TypeExpr, bool>? Takes = null) : CoverPattern;

    internal sealed record Or(IReadOnlyList<CoverPattern> Alternatives) : CoverPattern;

    public IEnumerable<CoverPattern> Alternated =>
        this is Or or ? or.Alternatives.SelectMany(a => a.Alternated) : [this];

    // Whether it says what it fits all the way down, so that what is left out can be told.
    public bool IsReadable => Alternated.All(p => p switch
    {
        Unreadable => false,
        Con con => con.Args.All(a => a.IsReadable),
        OfType type => type.Inner.IsReadable,
        _ => true
    });

    public bool IsShallow => this switch
    {
        Con con => con.Args.All(a => a is Wild),
        OfType type => type.Inner is Wild && !type.HasProperties,
        _ => false
    };
}

// What the head of a pattern written as a list names.
internal abstract record PatternHead
{
    internal sealed record Case(TypeDef Definition, string Name) : PatternHead;

    internal sealed record Named(TypeExpr Type, Func<TypeExpr, bool>? Takes = null) : PatternHead;
}

// Reads patterns, as they are written or as match has rewritten them.
internal static class CoverPatterns
{
    public static CoverPattern Read(SExprBase written, Func<Symbol, int, PatternHead?> resolve)
    {
        CoverPattern Next(SExprBase part) => Read(part, resolve);

        switch (written)
        {
            case Symbol:
                return CoverPattern.Wild.Instance;
            case VectorValue vector:
                return Items([.. vector.Items]);
            case List { IsEmpty: false, First: Symbol head } list:
                var parts = list.Rest.ToArray();
                switch (head.Name)
                {
                    case "%empty":
                        return Empty();
                    case "%cons" or "cons" when parts.Length == 2:
                        return Cons(Next(parts[0]), Next(parts[1]));
                    case "list":
                        return Items(parts);
                    case "or":
                        return new CoverPattern.Or([.. parts.Select(Next)]);
                    case "and":
                        var all = parts.Select(Next).Where(p => p is not CoverPattern.Wild).ToList();
                        return all.Count switch
                        {
                            0 => CoverPattern.Wild.Instance,
                            1 => all[0],
                            _ => all.Contains(CoverPattern.Unreadable.Instance)
                                ? CoverPattern.Unreadable.Instance
                                : CoverPattern.Opaque.Instance
                        };
                    // A function's result that any pattern takes is every value.
                    case "app" when parts.Length == 2 && Next(parts[1]) is CoverPattern.Wild:
                        return CoverPattern.Wild.Instance;
                    case "not" or "?" or "app" or "==" or "quote" or "dict" or "number" or "integer":
                        return CoverPattern.Opaque.Instance;
                }

                switch (resolve(head, parts.Length))
                {
                    case PatternHead.Case found:
                        var family = CoverFamily.Of(found.Definition, head.Name[..(head.Name.LastIndexOf('/') + 1)],
                            static _ => CoverType.Unknown);
                        var ctor = family.Ctors.FirstOrDefault(c => c.Name == found.Name);
                        return ctor is null || ctor.Arity != parts.Length
                            ? CoverPattern.Unreadable.Instance
                            : new CoverPattern.Con(ctor, [.. parts.Select(Next)]);
                    case PatternHead.Named named when parts.Length >= 1:
                        return new CoverPattern.OfType(head.Name, named.Type, Next(parts[0]), parts.Length > 1, named.Takes);
                    default:
                        return CoverPattern.Unreadable.Instance;
                }
            case List:
                return CoverPattern.Unreadable.Instance;
            default:
                return new CoverPattern.Con(CoverCtor.Constant(written), []);
        }

        CoverPattern Items(IReadOnlyList<SExprBase> items)
        {
            var rest = items.Count > 1 && items[^2] is Symbol { Name: "&" };
            var tail = rest ? Next(items[^1]) : Empty();
            for (var i = items.Count - (rest ? 3 : 1); i >= 0; i--) tail = Cons(Next(items[i]), tail);
            return tail;
        }

        static CoverPattern Empty() => new CoverPattern.Con(CoverFamily.List.Ctors[0], []);

        static CoverPattern Cons(CoverPattern first, CoverPattern rest) =>
            new CoverPattern.Con(CoverFamily.List.Ctors[1], [first, rest]);
    }
}
