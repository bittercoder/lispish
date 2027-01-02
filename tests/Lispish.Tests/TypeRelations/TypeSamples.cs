namespace Lispish.Tests;

/// <summary>A generated type, with values that are of it because of how it was made.</summary>
internal sealed record TypeSample(TypeExpr Type, SExprBase[] Members);

/// <summary>One generator for each kind of type, from a fixed seed.</summary>
internal sealed class TypeSamples : IDisposable
{
    private const string Declarations = """
        (defrecord Order [(id :type Integer)])
        (defrecord Note [(text :type String)])
        (defunion Shape (circle (r :type Integer)) (square (side :type Integer)))
        (defn of-shape [(x :type Shape)] x)
        (defprotocol Shown (shown [x]))
        (defmethod shown [(n Int64)] "n")
        (defn of-shown [(x :type Shown)] x)
        (defserver counter (init [] 0))
        (defn of-pid [(x :type (Pid counter))] x)
        """;

    private readonly Evaluator _evaluator = new();
    private readonly Random _random = new(68);
    private readonly TypeSample[] _atoms;
    private readonly TypeSample _order, _note, _shape;

    public TypeSamples()
    {
        _evaluator.EvalAll(Declarations);
        _order = new(_evaluator.TypeInSession("Order")!, Values("(Order 1)", "(Order 2)"));
        _note = new(_evaluator.TypeInSession("Note")!, Values("(Note \"a\")"));
        // A union's type as the run reads it, which no lookup by name gives.
        var ofShape = (ClosureValue)_evaluator.EvalAll("of-shape");
        _shape = new(ofShape.Types!.Each[0]!.Type, Values("(circle 1)", "(square 2)"));
        _atoms = [.. Atoms()];
        Kinds = new Dictionary<Type, Func<IEnumerable<TypeSample>>>
        {
            [typeof(NamedType)] = () => _atoms.Concat(Many(Container)),
            [typeof(RunRecord)] = () => [_order, _note],
            [typeof(WrittenRecord)] = () => [Written(_order), Written(_note)],
            [typeof(DeclaredUnion)] = () => [_shape],
            [typeof(ServerType)] = () => [new(((ClosureValue)_evaluator.EvalAll("of-pid")).Types!.Each[0]!.Type is NamedType { Arguments: [var server] } ? server : throw new InvalidOperationException(), [])],
            [typeof(DeclaredProtocol)] = () => [new(((ClosureValue)_evaluator.EvalAll("of-shown")).Types!.Each[0]!.Type, Values("1", "2"))],
            [typeof(TypeVariable)] = Variables,
            [typeof(TupleType)] = () => Many(Tuple),
            [typeof(ShapeType)] = () => Many(Shape),
            [typeof(UnionType)] = () => Many(Union),
            [typeof(IntersectionType)] = () => Intersections(),
            [typeof(ValuesType)] = () => Many(OneOf),
            [typeof(BoundedType)] = () => Many(Bounded),
            [typeof(WhereType)] = () => Many(Where),
            [typeof(FunctionType)] = () => Many(Function),
            [typeof(GenericType)] = Generics,
            [typeof(DotNetType)] = DotNetTypes,
            // A computed type that is not worked out yet, of which nothing is known.
            [typeof(ComputedTypes.Uncomputed)] = () => [new(new ComputedTypes.Uncomputed(new Symbol("T")), [])],
            [typeof(MatchType)] = Matches
        };
    }

    public Dictionary<Type, Func<IEnumerable<TypeSample>>> Kinds { get; }

    /// <summary>Runs a test written in a type, as the run does.</summary>
    public bool Passes(SExprBase test, SExprBase value) =>
        With([_evaluator.Eval(test), value], "(m0 m1)").IsTruthy;

    public void Dispose() => _evaluator.Dispose();

    /// <summary>Values that are tried against every type, besides the members of each.</summary>
    public SExprBase[] Junk() => Values(
        "nil", "true", "false", "0", "1", "-1", "2", "300", "100000", "3000000000", "100000000000000000000",
        "1/2", "1.0", "1.5", "1.5M", "\"\"", "\"a\"", "\"asc\"", "\\a", ":a", ":asc", "'a",
        "'()", "[]", "#{}", "{}", "[\"a\"]", "[1 2]", "'(1)", "{:id 1}", "{:id \"x\"}", "(fn [x] x)", "(range 3)");

    // Evaluates what is written with the values bound to m0, m1 and so on.
    private SExprBase With(SExprBase[] values, string written)
    {
        for (var i = 0; i < values.Length; i++) _evaluator.GlobalScope.Define($"m{i}", values[i]);
        return _evaluator.EvalAll(written);
    }

    private SExprBase[] Values(params string[] written) => [.. written.Select(w => _evaluator.EvalAll(w))];

    private IEnumerable<TypeSample> Atoms()
    {
        TypeSample Atom(string name, params string[] members) => new(new NamedType(name), Values(members));

        return
        [
            Atom("Any", "nil", "1", "\"a\""), Atom("Object", "1", "\"a\""), Atom("nil", "nil"), Atom("Nothing"),
            Atom("Integer", "1", "300", "100000000000000000000"), Atom("Number", "1", "1.5", "1/2"),
            Atom("Byte", "1"), Atom("Int16", "1", "300"), Atom("Int32", "1", "100000"), Atom("Int64", "1", "3000000000"),
            Atom("BigInteger", "100000000000000000000"), Atom("Ratio", "1/2"), Atom("Single", "(float 1.5)"),
            Atom("Double", "1.5"), Atom("Decimal", "1.5M"), Atom("String", "\"\"", "\"a\""), Atom("Char", "\\a"),
            Atom("Boolean", "true", "false"), Atom("Guid", "(System.Guid:Parse \"00000000-0000-0000-0000-000000000068\")"), Atom("DateTime", "System.DateTime:UnixEpoch"),
            Atom("Keyword", ":a"), Atom("Symbol", "'a"), Atom("List", "'()", "'(1)"), Atom("Vector", "[]", "[1]"),
            Atom("Set", "#{}", "#{1}"), Atom("Map", "{}", "{:a 1}"), Atom("LazySeq", "(range 3)"),
            Atom("Seq", "[]", "[1]"), Atom("Function", "(fn [x] x)"), Atom("Atom", "(atom 1)"),
            Atom("System.Uri", "(new System.Uri \"http://a.example\")"), Atom("System.IComparable", "1", "\"a\""),
            Atom("System.IDisposable", "(new System.IO.MemoryStream)")
        ];
    }

    private static IEnumerable<TypeSample> Many(Func<TypeSample> make) => Enumerable.Range(0, 14).Select(_ => make()).ToArray();

    private TypeSample Pick(IReadOnlyList<TypeSample> from) => from[_random.Next(from.Count)];

    private TypeSample Child(int depth = 1) => depth == 0 || _random.Next(3) > 0
        ? Pick([.. _atoms, _order, _shape])
        : _random.Next(4) switch
        {
            0 => Container(),
            1 => Union(),
            2 => Shape(),
            _ => Bounded()
        };

    private TypeSample Container()
    {
        var item = Child(0);
        var head = new[] { "List", "Vector", "Set", "Seq", "LazySeq", "Array", "Map" }[_random.Next(7)];
        var items = string.Join(' ', item.Members.Take(2).Select((_, i) => $"m{i}"));
        SExprBase Holding(string written) => With([.. item.Members.Take(2)], written.Replace("*", items));

        var none = items.Length == 0;
        return head switch
        {
            "List" => new(new NamedType(head, item.Type), [Holding("(list)"), Holding("(list *)")]),
            "Vector" or "Seq" => new(new NamedType(head, item.Type), [Holding("[]"), Holding("[*]")]),
            "Set" => new(new NamedType(head, item.Type), [Holding("#{}"), Holding("(set [*])")]),
            "Array" => new(new NamedType(head, item.Type),
                [new DotNetObject(Array.Empty<SExprBase>()), new DotNetObject(item.Members.Take(2).ToArray())]),
            "LazySeq" => new(new NamedType(head, item.Type), none ? [] : [Holding("(map identity [*])")]),
            _ => new(new NamedType(head, new NamedType("Keyword"), item.Type),
                none ? Values("{}") : [.. Values("{}"), Holding("{:a m0}")])
        };
    }

    private TypeSample Tuple()
    {
        var items = Enumerable.Range(0, _random.Next(1, 3)).Select(_ => Child()).ToArray();
        SExprBase[] members = items.All(i => i.Members.Length > 0)
            ? [new VectorValue([.. items.Select(i => i.Members[0])]), new VectorValue([.. items.Select(i => i.Members[^1])])]
            : [];
        return new(new TupleType([.. items.Select(i => i.Type)]), members);
    }

    private TypeSample Shape()
    {
        var entries = new[] { "id", "name" }.Take(_random.Next(1, 3))
            .Select(key => (Key: key, Value: Child(0), Optional: _random.Next(4) == 0)).ToArray();
        var members = new System.Collections.Generic.List<SExprBase>();
        if (entries.All(e => e.Optional)) members.Add(_evaluator.EvalAll("{}"));
        if (entries.All(e => e.Value.Members.Length > 0))
        {
            var pairs = string.Join(' ', entries.Select((e, i) => $":{e.Key} m{i}"));
            members.Add(With([.. entries.Select(e => e.Value.Members[0])], $"{{{pairs}}}"));
        }

        return new(new ShapeType([.. entries.Select(e => new ShapeEntry(e.Key, e.Value.Type, e.Optional))]), [.. members]);
    }

    private TypeSample Union()
    {
        var one = Child(0);
        var other = _random.Next(3) == 0 ? _atoms.Single(a => a.Type.Equals(TypeExpr.Nil)) : Child(0);
        return new(new UnionType(one.Type, other.Type), [.. one.Members, .. other.Members]);
    }

    // Random pairs seldom share a value, so these are pairs of which one is known to take the other's members.
    private IEnumerable<TypeSample> Intersections()
    {
        TypeSample Both(string one, string other, params string[] members) =>
            new(new IntersectionType(new NamedType(one), new NamedType(other)), Values(members));

        return
        [
            Both("Integer", "Number", "1"), Both("Number", "System.IComparable", "1", "1.5"),
            Both("String", "System.IComparable", "\"a\""), Both("Seq", "Vector", "[]", "[1]"),
            Both("Object", "String", "\"a\""), Both("Any", "Keyword", ":a"), Both("String", "Integer"),
            Both("System.IDisposable", "System.IComparable")
        ];
    }

    private TypeSample OneOf()
    {
        SExprBase[] choices = Values("1", "2", "\"asc\"", "\"a\"", ":a", ":asc", "true", "nil", "\\a", "1.5");
        var values = choices.OrderBy(_ => _random.Next()).Take(_random.Next(1, 4)).ToArray();
        var open = _random.Next(6) == 0;
        return new(new ValuesType(open, [.. values.Select(v => new TypeValue(v))]), values);
    }

    private TypeSample Bounded()
    {
        (string Name, string Bound, int To, string[] Members)[] made =
        [
            ("Integer", "min", 0, ["1", "300"]), ("Integer", "max", 10, ["-1", "2"]), ("Int32", "min", 1, ["1", "2"]),
            ("Number", "min", 0, ["1", "1.5"]), ("Double", "max", 2, ["1.5"]), ("String", "min-length", 1, ["\"a\""]),
            ("String", "max-length", 0, ["\"\""]), ("List", "min-length", 1, ["'(1)"]), ("Vector", "max-length", 0, ["[]"])
        ];
        var (name, bound, to, members) = made[_random.Next(made.Length)];
        return new(new BoundedType(new NamedType(name), new Bound(bound, new IntValue(to))), Values(members));
    }

    private TypeSample Where()
    {
        (string Name, string Test, string[] Members)[] made =
        [
            ("Integer", "even?", ["2", "300"]), ("Integer", "pos?", ["1"]), ("Number", "zero?", ["0"]),
            ("String", "(fn [s] (= s \"\"))", ["\"\""]), ("Any", "nil?", ["nil"])
        ];
        var (name, test, members) = made[_random.Next(made.Length)];
        return new(new WhereType(new NamedType(name), Parser.ParseAll(test).Single(), test), Values(members));
    }

    // A function's parameters are not asked when it arrives, so any function is a member.
    private TypeSample Function()
    {
        var parameters = Enumerable.Range(0, _random.Next(0, 3)).Select(_ => Child().Type).ToArray();
        var written = string.Join(' ', parameters.Select((_, i) => $"p{i}"));
        return new(new FunctionType(parameters, Child().Type), Values($"(fn [{written}] nil)"));
    }

    // As the text alone declares it.
    private static TypeSample Written(TypeSample record) =>
        new(new WrittenRecord(((DeclaredType)record.Type).Name, new Lazy<IReadOnlyList<RecordField>>(() => [])),
            record.Members);

    private IEnumerable<TypeSample> DotNetTypes() =>
    [
        new(new DotNetType(typeof(long)), Values("1", "300")), new(new DotNetType(typeof(string)), Values("\"a\"")),
        new(new DotNetType(typeof(IComparable)), Values("1", "\"a\"")),
        new(new DotNetType(typeof(Uri)), Values("(new System.Uri \"http://a.example\")"))
    ];

    private IEnumerable<TypeSample> Variables() =>
    [
        new(new TypeVariable("A"), Values("nil", "1", "\"a\"")),
        new(new TypeVariable("B") { Constraints = ["System.IComparable"] }, Values("1", "\"a\"")),
        new(new TypeVariable("C") { Constraints = ["System.IDisposable"] }, Values("(new System.IO.MemoryStream)"))
    ];

    private IEnumerable<TypeSample> Generics()
    {
        TypeSample Generic(string name, TypeExpr body, params string[] members) =>
            new(new GenericType(name, ["A"], body), Values(members));

        var a = new TypeVariable("A");
        return
        [
            Generic("Many", new NamedType("List", a), "'()", "'(1)"),
            Generic("Maybe", new UnionType(a, TypeExpr.Nil), "nil", "1"),
            Generic("Pair", new TupleType(a, a), "[1 2]")
        ];
    }

    private IEnumerable<TypeSample> Matches()
    {
        TypeExpr Read(SExprBase written, IReadOnlyList<string> variables) => TypeSyntax.Read(written,
            symbol => variables.Contains(symbol.Name) || symbol.Name == "T"
                ? new TypeVariable(symbol.Name)
                : new NamedType(symbol.Name));

        return new[] { "(match-type T [E] (List E) E _ T)", "(match-type T [] String Integer _ nil)" }
            .Select(written => new TypeSample(MatchType.Read((List)Parser.ParseAll(written).Single(), Read), []));
    }
}
