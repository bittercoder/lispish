namespace Lispish;

// A type that was worked out, and why it is what it is, for an error to say.
internal sealed record Inferred(TypeExpr Type, string? Why = null, SourcePosition At = default)
{
    // That .NET made the value, so a sequence of it is not one of Lispish's.
    public bool DotNetHeld { get; init; }

    // What found the type where none was declared, as a matches? or the pattern of a match, or null.
    public string? FoundBy { get; init; }

    // The type of what new made here, which is of that class itself. A copy with another type may not be.
    public TypeExpr? Made { get; init; }

    public bool Exact => ReferenceEquals(Made, Type);

    // The type that first, get or the like gave. A copy with another type has nil from elsewhere too, or none.
    public TypeExpr? LookedUp { get; init; }

    public bool Lookup => ReferenceEquals(LookedUp, Type);

    // Whether the program declared the choices of a union in the type. A union in a library's signature did not come
    // from the program, and strict mode does not ask about it.
    public bool OwnChoices { get; init; }

    // How many items a collection that is written out has, for as long as it is that collection.
    public (int Count, TypeExpr Type)? Holding { get; init; }

    public int AtLeast => Type is TupleType tuple ? tuple.Items.Count
        : Holding is var (count, type) && ReferenceEquals(type, Type) ? count
        : 0;

    // How many items each item of a written collection has at least.
    public int ItemsAtLeast { get; init; }

    // That branches were joined to make it, so its choices are the program's but no declaration says the type.
    public bool Branched { get; init; }

    // Whether a declaration says the type, rather than what was worked out.
    public bool Stated => OwnChoices && !Branched;

    // The map that was written, for as long as the value is that map: a copy with another type is another value.
    public (MapValue Map, TypeExpr Type)? Literal { get; init; }

    public MapValue? Written => Literal is var (map, type) && ReferenceEquals(type, Type) ? map : null;

    // The declaration that the type was read from, which a copy of the declared name keeps.
    public DeclaredParameter? Declaration { get; init; }

    // Only for as long as the type is the declared one: a test or a call that changes it leaves the declaration behind.
    public DeclaredParameter? StillDeclared => ReferenceEquals(Declaration?.Type, Type) ? Declaration : null;
}

// What a name calls, as far as the types of a call are worked out from it.
internal abstract record Callable
{
    // A function of the program's that declares types.
    internal sealed record Program(ClosureValue Closure) : Callable;

    internal sealed record Library(CallSignature Signature) : Callable;

    internal sealed record Constructor(DeclaredType Record) : Callable;
}

// What inference asks of whatever reads the program: what names are declared as, bound to and call.
internal interface ITypeSource
{
    Inferred? Declared(Symbol name);

    // The declaration that a name is itself declared by, or null.
    DeclaredParameter? DeclaredAs(Symbol name);

    // Where the one local or definition that a name means is declared, or null.
    int? BindingOf(Symbol name);

    Callable? CalleeOf(Symbol head);

    // What the attributes of the C# member that a call is of declare, and the call with only what its parameters take.
    (CallSignature Signature, List Call)? DotNetCall(List call);

    // The arguments of a .NET call, or of a cast, that are functions given where a delegate is taken.
    IReadOnlyList<DelegateArgument> Delegates(List call);

    // What a property or field of the first parameter of a member of a class is declared.
    Inferred? Property(Symbol target, string name);

    // Whether a name is the language's own here, and not a local or something that the program defines.
    bool IsLanguage(Symbol head);

    // What a function of the program's that declares no result gives, or null.
    Inferred? ResultOf(Symbol head);

    // What await gives of a call of an async function that declares no result, or null.
    Inferred? AwaitedOf(Symbol head);

    // The type that a written type means, or null. The names listed are type variables.
    TypeExpr? ReadType(SExprBase type, IReadOnlyList<string> variables);

    // The full name of the .NET type that a written name means here, by an import or otherwise, or null.
    string? DotNetTypeName(Symbol written);

    // The shape of the macro that a name calls here, or null.
    Evaluator.SpecialForm? ShapeOf(Symbol head);

    // Whether a name calls a macro of the program's, whose code is not read here.
    bool IsMacro(Symbol head);

    // The server that defserver defines by a name, or null.
    ServerDefinition? ServerOf(Symbol name);

    // What .NET says that a call of a static method gives, or null.
    Inferred? StaticResult(List call);

    // What (new Name ...) makes.
    Inferred? Constructed(Symbol written);

    // What .NET says that .Member of a value gives, where the value's type is known, or null.
    Inferred? MemberResult(List call);

    // The function of lispish.frames that a name calls here, by its own name, or null.
    string? FrameVerb(Symbol head);

    // The type of the queue that a call of lispish.stm's queue-of makes, or null for any other code.
    TypeExpr? QueueOf(List call);

    void UnknownColumn(string message, SourcePosition at, string label, string hint, string name,
        IReadOnlyList<string> near, Inferred origin);

    void Report(string message, SourcePosition at, string label, Inferred origin, string hint,
        Question raised = Question.NeverFits, string? headline = null);

    // The parameter and the body of a function of one parameter whose body is a single expression. The body has no
    // positions.
    (string Parameter, List Test)? TestOf(Symbol head);

    // Whether the program defines a name for itself, other than by declaring a type that makes it.
    bool IsRedefined(Symbol head);

    // The whole form that defines a function of the file by this name, or null.
    List? DefinitionOf(Symbol name);

    // The library's Flow, whatever the program calls by that name.
    TypeExpr? GraphType { get; }

    // Whether a type given where another is taken is to be reported.
    Question? Raises(SExprBase site, TypeExpr given, TypeExpr wanted, bool fromLookup, bool declared = false);

    // A key that some cases of a union do not have.
    void MayLackKey(string message, SourcePosition at, string label, Inferred origin, string hint);
}

// A function given as an argument, the delegate's parameter that takes it, and what that calls it with.
internal sealed record DelegateArgument(int Argument, string Parameter, FunctionType Function);

// The types of code that declares none, worked out on demand: from literals, what is declared, what functions return and
// what goes through the type variables of their signatures. Unknown is null, and nothing is said of it.
internal sealed partial class Inference(ITypeSource source)
{
    // Those of the program that is being read.
    public Conversions Conversions { get; init; } = new();

    private readonly Dictionary<int, Func<Inferred?>> _bindings = [];

    private readonly Dictionary<int, Inferred?> _bound = [];

    private Dictionary<List, Inferred?> _calls = new(ReferenceEqualityComparer.Instance);

    // What is being worked out, so that a definition in terms of itself ends.
    private HashSet<int> _working = [];

    private int _depth;

    // What answers for code whose type .NET says, where that is asked for.
    public Func<SExprBase, Inferred?>? Foreign { get; set; }

    // Whether set! writes to what is declared at a place, so that what it started as says nothing of it.
    public Func<int, bool> IsAssignedAt { get; set; } = static _ => false;

    public void Bind(int declaration, Func<Inferred?> type) => _bindings[declaration] = type;

    public void BindValue(int declaration, Symbol name, SExprBase value)
    {
        _values[declaration] = value;
        Bind(declaration, () => (KeptTask(value) ?? TypeOf(value)) is not { } found
            ? null
            // What a test has found a name to be is not widened again.
            : found with
            {
                Type = value is Symbol tested && Narrows(tested) ? found.Type : SumTypes.Widened(found.Type),
                Why = found.Why ?? $"{name.Name} is {Said(value)}"
            });
    }

    // Whether code is a call that gives what a task holds, which is what an async function returns for it.
    public bool GivesTask(SExprBase code) => KeptTask(code) is not null;

    // A call that is kept is a task of what the function says it returns. Where the call is a result instead, an async
    // function gives what the task holds, so TypeOf says nothing of it.
    private Inferred? KeptTask(SExprBase value) =>
        value is List { First: Symbol head } made && (Awaited(head) ?? Replied(made)) is { } held
            ? held with { Type = new NamedType(TypeNames.Task, held.Type), Why = $"{head.Name} returns a task" }
            : null;

    // The names that were worked out, with where each is declared.
    public IEnumerable<(int Declaration, TypeExpr Type)> Bound()
    {
        foreach (var declaration in _bindings.Keys)
            if (OfBinding(declaration) is { } found)
                yield return (declaration, found.Type);
    }

    /// <summary>The name of the type of a literal that has one; null for nil and for what is not a literal.</summary>
    public static string? LiteralName(SExprBase code) => code switch
    {
        StringValue => "String",
        IntValue or BigIntValue or ByteValue => "Integer",
        DecimalValue => "Decimal",
        FloatValue => "Single",
        DoubleValue => "Double",
        BooleanValue => "Boolean",
        KeywordValue => "Keyword",
        CharacterValue => "Char",
        _ => null
    };

    public Inferred? TypeOf(SExprBase code)
    {
        if (_given.TryGetValue(code, out var given)) return given;
        if (_depth > 40) return null;
        _depth++;
        try
        {
            if (Foreign?.Invoke(code) is { } foreign) return code is Symbol written ? Refine(written, foreign) : foreign;
            return code switch
            {
                _ when LiteralName(code) is { } name => new(new NamedType(name)),
                NilValue => new(TypeExpr.Nil),
                Symbol symbol => Refine(symbol, source.Declared(symbol) ?? (source.BindingOf(symbol) is { } at ? OfBinding(at) : null)),
                VectorValue vector => Counted(Items("Vector", vector.Items), vector.Items.Length),
                // In an order of their own, which a set's items and a map's entries have none of from one run to the next.
                SetValue set => Counted(Items("Set", set.Items.OrderBy(item => item.ToSyntax(), StringComparer.Ordinal)), set.Items.Count),
                MapValue map => Counted(Map(map), map.Items.Count),
                List { IsEmpty: false } call => Called(code, "list") is { } listed ? Counted(Call(call), listed.Length - 1)
                    : Called(code, "quote") is [_, List quoted] ? Counted(Call(call), quoted.Count)
                    : Call(call),
                _ => null
            };
        }
        finally
        {
            _depth--;
        }
    }

    private static Inferred? Counted(Inferred? found, int count) =>
        found is null ? null : found with { Holding = (count, found.Type) };

    public Inferred? OfBinding(int declaration)
    {
        if (IsAssignedAt(declaration)) return null;
        if (_bound.TryGetValue(declaration, out var found)) return found;
        if (!_bindings.TryGetValue(declaration, out var work) || !_working.Add(declaration)) return null;
        found = work();
        _working.Remove(declaration);
        _probedBindings?.Add(declaration);
        return _bound[declaration] = found;
    }

    // The type of each item is asked of typeOf where they are not code to be run.
    private Inferred? Items(string container, IEnumerable<SExprBase> items, Func<SExprBase, Inferred?>? typeOf = null)
    {
        TypeExpr? joined = null;
        Inferred? first = null;
        var shortest = int.MaxValue;
        foreach (var item in items)
        {
            if ((typeOf ?? TypeOf)(item) is not { } found) return new(new NamedType(container, TypeExpr.Any));
            first ??= found;
            shortest = Math.Min(shortest, found.AtLeast);
            joined = joined is null ? found.Type : Unify.Join(joined, found.Type);
        }

        return new(new NamedType(container, joined ?? TypeExpr.Any), first?.Why, first?.At ?? default)
            { ItemsAtLeast = joined is null ? 0 : shortest };
    }

    // A quoted value is the data as written: a name in it is a symbol and a list is not a call.
    private Inferred? Quoted(SExprBase data)
    {
        if (LiteralName(data) is { } name) return new(new NamedType(name));
        return data switch
        {
            List list => Items("List", list, Quoted),
            VectorValue vector => Items("Vector", vector.Items, Quoted),
            NilValue => new(TypeExpr.Nil),
            Symbol => new(new NamedType("Symbol")),
            _ => null
        };
    }

    private Inferred Map(MapValue map)
    {
        var entries = map.Items.OrderBy(e => e.Key.ToSyntax(), StringComparer.Ordinal).ToList();
        var keys = Items("Map", entries.Select(e => e.Key))!.Type as NamedType;
        var values = Items("Map", entries.Select(e => e.Value))!.Type as NamedType;
        var type = new NamedType("Map", keys!.Arguments[0], values!.Arguments[0]);
        return new(type) { Literal = (map, type) };
    }

    private Inferred? Call(List call)
    {
        if (_calls.TryGetValue(call, out var known)) return known;
        _calls[call] = null;
        // What a call gives is not the map that any part of it wrote.
        var worked = Worked(call);
        // Only the call of new is sure of the class: what another call hands on may have been changed on the way.
        if (worked?.Made is not null && call is not { First: Symbol { Package: null, Name: "new" } }) worked = worked with { Made = null };
        if (worked?.Literal is not null) worked = worked with { Literal = null };
        // A shape says what each of its keys holds, so get of one is judged as the keyword is.
        if (worked is not null && call.First is Symbol { Name: "first" or "second" or "last" or "nth" or "get" } lookup
            && source.IsLanguage(lookup) && !ReadsShapeKey(call))
            worked = worked with { LookedUp = worked.Type };
        return _calls[call] = RefineLookup(call, worked);
    }

    // What a keyword reads of a map that says what its values are: one of them, or nil where the key is not there.
    private Inferred? Keyed(Inferred target, KeywordValue key) =>
        TypeSubstitution.WithoutNil(target.Type) is NamedType { Name: "Map" }
        && Under(target, key, mayBeMissing: true) is { } held
            ? LookedUpNil(held)
            : null;

    private bool ReadsShapeKey(List call) =>
        call is { Count: 3 or 4, First: Symbol { Name: "get" } } && call[2] is KeywordValue
        && TypeOf(call[1]) is { } target && Intersection.ShapeIn(TypeSubstitution.WithoutNil(target.Type)) is not null;

    private Inferred? Worked(List call)
    {
        var arguments = call.Rest.ToArray();
        if (call.First is KeywordValue key)
            return arguments is [var target] && TypeOf(target) is { } record
                ? Entry(record, key) ?? Keyed(record, key) ?? Field(key, record, target, call.Position)
                : null;
        if (call.First is not Symbol head) return null;
        if (Spawned(head, arguments) is { } spawned) return spawned;
        if (source.Delegates(call) is { Count: > 0 } delegates)
            Generically(head.Name == "new" && arguments[0] is Symbol made ? $"new {made.Name}" : head.Name,
                ParametersOf(delegates, arguments.Length), null, arguments, call);
        if (source.DotNetCall(call) is { Signature: { Result: { } given } dotNet })
            return new(given, $"{dotNet.Name} returns {Unify.Show(given)}");
        if (head is { Package: null, Name: "new" } && arguments is [Symbol written, ..] && source.IsLanguage(head))
            return source.Constructed(written) is { } made ? made with { Made = made.Type } : null;
        if (head.Package is not null && source.StaticResult(call) is { } stated) return stated;
        if (head.Name is ['.', .. var member] && arguments is [Symbol self] && source.Property(self, member) is { } property)
            return property;
        if ((DotNet.IsMemberName(head.Name) || Evaluator.MayBeChain(head)) && source.MemberResult(call) is { } read)
            return read;
        if (source.IsLanguage(head) && Form(head.Name, call, out var formed)) return formed;
        if (source.FrameVerb(head) is { } verb)
        {
            // A verb that says nothing of columns is typed by its signature.
            if (Frames(verb, call, out var framed)) return framed;
        }
        else if (Shaped(call) is { } shaped) return Result(shaped);

        if (source.QueueOf(call) is { } queue) return new(queue, $"it is made by {head.ToSyntax()}");

        if (source.CalleeOf(head) is not { } callee)
            return HeldResult(head, HeldAs(head))
                ?? source.ResultOf(head)
                ?? (DeclaredPredicate(head) is null ? null : new(new NamedType("Boolean")));
        switch (callee)
        {
            case Callable.Constructor made:
                return new(Made(made.Record, arguments));
            case Callable.Program { Closure: var closure }:
                if (closure.IsAsync) return null;
                if (closure.TypeVariables.Count > 0 || closure.Types?.Each.Any(t => t?.Type is FunctionType) == true)
                {
                    // One worked out of the body is in terms of the type variables, as a declared one is.
                    var worked = closure.Returns is null ? source.ResultOf(head) : null;
                    return Generically(head.Name, ParametersOf(closure), closure.Returns?.Type ?? worked?.Type, arguments, call,
                        arityJudged: true) is { } solved
                        ? solved with
                            {
                                OwnChoices = solved.OwnChoices || closure.Returns?.Type is UnionType,
                                Branched = solved.Branched && closure.Returns?.Type is not UnionType
                            }
                        : worked is not null && !Unify.HasVariables(worked.Type) ? worked : null;
                }
                if (closure.Returns is { Type.Spelling.Match: { } match } all && match.ResultOf(closure, all.Type, call) is { } chosen)
                    return new(chosen, $"{head.Name} returns {Unify.Show(chosen)}, as {chosen.Spelling.Because}", all.At)
                        { OwnChoices = true };
                return closure.Returns is { } returns
                    ? new(returns.Type, $"{head.Name} returns {Unify.Show(returns.Type)}", returns.At) { OwnChoices = true }
                    : source.ResultOf(head);
            case Callable.Library { Signature: var signature }:
                if (!signature.Accepts(arguments.Length)) return null;
                if (head.Name == "sort-by" && arguments.Length > 1 && source.IsLanguage(head))
                    JudgeKey(arguments[0], arguments[^1], call);
                if (head.Name is "send" or "send-off" && arguments.Length > 1 && source.IsLanguage(head))
                    JudgeCellFunction(head.Name, call);
                if (Special(head.Name, arguments) is { } special) return special;
                if (head is { Package: "ch", Name: "split" } or { Package: null, Name: "ch/split" }
                    && SplitPorts(arguments) is { } ports) return ports;
                if (signature.Parameters.Any(p => p.Type is { } t && (Unify.HasVariables(t) || HasFunction(t))))
                    return Generically(head.Name, ParametersOf(signature, arguments.Length), signature.Result, arguments, call);
                if (head.Name is "+" or "-" or "*" or "inc" or "dec" && SameNumber(arguments) is { } number) return number;
                return signature.Result is { } result && !result.Equals(TypeExpr.Any)
                    ? new(result, $"{head.Name} returns {Unify.Show(result)}")
                    : null;
            default:
                return null;
        }
    }

    // The case of a generic sum is of what its arguments are. A variable that no field of the case mentions stands for
    // no value at all, so that (none) is an Option of anything.
    private TypeExpr Made(DeclaredType record, SExprBase[] arguments)
    {
        if (record.Declared is not { Definition: { Parameters.Count: > 0 } sum } use
            || sum.Case(use.CaseName ?? sum.Name) is not { } made || made.Fields.Count != arguments.Length)
            return record;

        var bindings = new Bindings();
        var unknown = new HashSet<string>(StringComparer.Ordinal);
        var mentioned = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < arguments.Length; i++)
        {
            var names = Variables(made.Fields[i].Type);
            mentioned.UnionWith(names);
            if (TypeOf(arguments[i]) is { } given && !given.Type.Equals(TypeExpr.Any))
                bindings.Match(made.Fields[i].Type, given.Type, given);
            else unknown.UnionWith(names);
        }

        TypeExpr[] applied = made.As?.Declared is { } instance
            // The case says what it makes, of which its fields say what the parameters are.
            ? [.. instance.Arguments.Select(a => Unify.HasVariables(a) ? Filled(a) : a)]
            :
            [
                .. sum.Parameters.Select(p => unknown.Contains(p) ? TypeExpr.Any
                    : bindings[p]?.Type ?? (mentioned.Contains(p) ? TypeExpr.Any : Never))
            ];
        return applied.All(a => a.Equals(TypeExpr.Any)) ? record : SumTypes.Applied(record, use with { Arguments = applied });

        TypeExpr Filled(TypeExpr said) =>
            Variables(said).All(v => !unknown.Contains(v) && bindings[v] is not null) ? bindings.Apply(said) : TypeExpr.Any;
    }

    private static IReadOnlyList<string> Variables(TypeExpr type)
    {
        var found = new System.Collections.Generic.List<string>();
        TypeSubstitution.Of(type, v =>
        {
            found.Add(v.Name);
            return null;
        });
        return found;
    }

    // What a sum is applied to where a value is of it, perhaps or nil.
    private static IReadOnlyList<TypeExpr> ArgumentsOf(TypeExpr? type, TypeDef sum) =>
        type is not null && TypeSubstitution.WithoutNil(type).Declared is { } use && SumTypes.SameDefinition(sum, use.Definition)
            ? use.Arguments
            : [];

    // The declared type of a field of a case, with what the sum is applied to filled in; Any where that is not known.
    private static TypeExpr FieldType(TypeExpr declared, TypeDef sum, TypeCase made, IReadOnlyList<TypeExpr> arguments)
    {
        var solved = SumTypes.Solve(sum, made, arguments);
        var filled = TypeSubstitution.Of(declared, v => solved?.GetValueOrDefault(v.Name) ?? TypeExpr.Any);
        return Unify.HasVariables(filled) ? TypeExpr.Any : filled;
    }

    // The channels of a split, where its ports are written out, as it gives one under each and nothing else.
    private Inferred? SplitPorts(SExprBase[] arguments)
    {
        var at = Array.FindIndex(arguments, a => a is KeywordValue { Name: "ports" });
        if (at < 0 || at + 1 >= arguments.Length || ItemsWritten(arguments[at + 1]) is not { } written
            || !written.All(port => port is KeywordValue))
            return null;
        var channel = new NamedType("Chan");
        return new(new ShapeType([.. written.Cast<KeywordValue>().Select(port => port.Name).Distinct()
            .Select(name => new ShapeEntry(name, channel))]), "ch/split gives a channel for each port");
    }

    // The items of a vector or list that is written out, or null where they are only known when it runs.
    private IEnumerable<SExprBase>? ItemsWritten(SExprBase code) => code switch
    {
        VectorValue vector => vector.Items,
        List { Count: 2, First: Symbol { Name: "quote" } } quoted => quoted[1] as List,
        List { IsEmpty: false, First: Symbol { Name: "list" or "vector" } head } call when source.IsLanguage(head) => call.Rest,
        _ => null
    };

    // What a signature cannot say.
    private Inferred? Special(string name, SExprBase[] arguments)
    {
        switch (name)
        {
            // What is assoc'd is of the kind that it was, and with nil it is a map.
            case "assoc" when arguments.Length >= 3:
                if (TypeOf(arguments[0]) is not { } whole) return null;
                return TypeSubstitution.WithoutNil(whole.Type) switch
                {
                    NamedType { Name: "Map", Arguments: [var keys, var values] } when whole.Written is null => whole with
                    {
                        Type = new NamedType("Map", Added(keys, 1), Added(values, 2))
                    },
                    var kind when kind.Equals(TypeExpr.Nil) || kind is NamedType { Name: "Map" } => whole with { Type = new NamedType("Map", TypeExpr.Any, TypeExpr.Any) },
                    NamedType { Name: "Vector", Arguments: [var items] } => whole with { Type = new NamedType("Vector", Added(items, 2)) },
                    NamedType { Name: "Vector" } => whole with { Type = new NamedType("Vector", TypeExpr.Any) },
                    _ => null
                };
            case "send" when arguments is [var to, var message, ..]:
                return TypeOf(to) is { } receiver ? Sent(receiver.Type, message) : null;
            // Its signature has one parameter, but one collection gives a set of its items, and so do several arguments.
            case "set":
                if (arguments is not [var only]) return Items("Set", arguments);
                if (TypeOf(only) is not { } collection) return null;
                return collection with
                {
                    Type = new NamedType("Set", ItemsOf(collection.Type, "Seq")
                        ?? (collection.Type is NamedType { Name: var scalar } && Unify.IsNumber(scalar) ? collection.Type : TypeExpr.Any))
                };
            case "sort" or "sort-by" when arguments.Length > 0:
                return TypeOf(arguments[^1]) is { } sorted && ItemsOf(sorted.Type, "Seq") is { } item
                    ? sorted with { Type = new NamedType("Seq", item) }
                    : null;
            case "conj" when arguments.Length > 1:
                if (TypeOf(arguments[0]) is not { Type: NamedType { Arguments: [var held] } container } into) return null;
                foreach (var added in arguments.Skip(1))
                    held = Unify.Join(held, TypeOf(added)?.Type ?? TypeExpr.Any);
                // Adding to a lazy sequence gives one that is not lazy.
                return into with { Type = new NamedType(container.Name == "LazySeq" ? "Seq" : container.Name, held) };
            // Only in front of a list or nil does cons give a List.
            case "cons" when arguments.Length == 2
                && TypeOf(arguments[1]) is { Type: NamedType { Name: "LazySeq" or "Vector", Arguments: [var rest] } } tail:
                return tail with { Type = new NamedType("Seq", Unify.Join(rest, TypeOf(arguments[0])?.Type ?? TypeExpr.Any)) };
            case "nth" when arguments.Length is 2 or 3:
                return Nth(arguments);
            case "get" when arguments.Length >= 2:
                if (TypeOf(arguments[0]) is not { } target) return null;
                if (arguments is [_, KeywordValue or StringValue, var fallback] && target.Written is { } map
                    && Lacks(map, arguments[1]))
                    return Absent(map, arguments[1], fallback);
                if (Entry(target, arguments[1]) is { } entry) return entry;
                if (arguments is [_, KeywordValue key, ..] && arguments.Length <= 3
                    && Intersection.ShapeIn(TypeSubstitution.WithoutNil(target.Type)) is not null)
                    return Got(key, target, arguments);
                var under = DictionaryTypes.Of(target.Type) is { Value: var stored } ? stored : target.Type switch
                {
                    NamedType { Name: "Map", Arguments: [_, var value] } => value,
                    NamedType { Name: "Vector", Arguments: [var element] } when arguments.Length == 3 => element,
                    _ => null
                };
                return under is null || under.Equals(TypeExpr.Any) ? null
                    : OrMissing(target with { Type = under }, arguments.Length > 2 ? arguments[2] : null, "get");
            default:
                return null;
        }

        // What is held with what assoc puts there, which is every second argument from one of them. It is Any where that
        // is of another type than what was held.
        TypeExpr Added(TypeExpr held, int from)
        {
            var empty = held is NamedType { Name: "Nothing" };
            var joined = held;
            for (var i = from; i < arguments.Length; i += 2)
                joined = Unify.Join(joined, TypeOf(arguments[i]) is { } added ? SumTypes.Widened(added.Type) : TypeExpr.Any);
            return empty || joined.Equals(held) ? joined : TypeExpr.Any;
        }
    }

    // What a written map holds under a key that is written too, which is nil where it lacks the key.
    private Inferred? Entry(Inferred target, SExprBase key)
    {
        if (key is not (KeywordValue or StringValue) || target.Written is not { } map) return null;
        if (Lacks(map, key)) return Absent(map, key, null);
        return map.Items.TryGetValue(key, out var held) && TypeOf(held) is { } found
            ? found with { Type = SumTypes.Widened(found.Type) }
            : null;
    }

    // What stands for a key that a map lacks: the default, or else nil.
    private Inferred? Absent(MapValue map, SExprBase key, SExprBase? fallback) =>
        fallback is null ? new(TypeExpr.Nil, $"this map has no {key.ToSyntax()} key", map.Position) : TypeOf(fallback);

    private static bool Lacks(MapValue map, SExprBase key) => !map.Items.ContainsKey(key) && !Admit.HasWorkedOutKey(map);

    // (get m :k) of a shape is (:k m), or with a default one or the other.
    private Inferred? Got(KeywordValue key, Inferred target, SExprBase[] arguments)
    {
        if (Field(key, target, arguments[0], key.Position) is not { } held) return null;
        if (arguments.Length < 3) return held;
        // The default stands in where the key is absent, so only a nil that the key itself can hold is left.
        var entry = Intersection.ShapeIn(TypeSubstitution.WithoutNil(target.Type))!.Entries.First(e => e.Key == key.Name);
        if (TypeSubstitution.WithoutNil(entry.Type) == entry.Type)
            held = held with { Type = TypeSubstitution.WithoutNil(held.Type) };
        return OrMissing(held, arguments[2], "get");
    }

    private static bool HasFunction(TypeExpr type) =>
        type is FunctionType || type is UnionType union && union.Choices.Any(HasFunction);

    // Numbers of one kind stay that kind.
    private Inferred? SameNumber(SExprBase[] arguments)
    {
        Inferred? one = null;
        foreach (var argument in arguments)
        {
            if (TypeOf(argument) is not { } bounded) return null;
            // A call that never returns gives no number of another kind.
            if (bounded.Type.Equals(Never)) continue;
            if (AsCounted(bounded.Type) is not NamedType { Name: "Integer" or "Decimal" or "Double" } named)
                return null;
            var found = bounded with { Type = named };
            if (one is not null && !one.Type.Equals(named)) return null;
            one ??= found;
        }

        return one ?? (arguments.Length > 0 ? new(Never) : null);
    }

    // What a number counts as in arithmetic. The checker knows of no sizes, and what two sized integers give is an
    // Integer of one size or none.
    private static TypeExpr? AsCounted(TypeExpr? type) =>
        Unbounded(type) is var found && found is NamedType { Arguments.Count: 0 } named
        && Sizes.Named(named.Name) != IntSize.None ? new NamedType("Integer") : found;

    // A result of arithmetic need not be within the bounds of what it was worked out from.
    private static TypeExpr? Unbounded(TypeExpr? type) => type is BoundedType bounded ? bounded.Type : type;

    private sealed record Wanted(string Name, TypeExpr? Type, bool IsRest = false);

    // The parameter that each argument is for, as far as they are given by their place.
    private static List<Wanted> ParametersOf(ClosureValue closure) =>
    [
        .. closure.Parameters.Take(closure.Parameters.Length - closure.KeyCount)
            .Select((name, i) => new Wanted(name, closure.Types?.Each[i]?.Type,
                closure.IsVariadic && i == closure.Required + closure.OptionalCount))
    ];

    private static List<Wanted> ParametersOf(IReadOnlyList<DelegateArgument> delegates, int given) =>
    [
        .. Enumerable.Range(0, given).Select(i => delegates.FirstOrDefault(d => d.Argument == i) is { } taken
            ? new Wanted(taken.Parameter, taken.Function)
            : new Wanted("", null))
    ];

    private static List<Wanted> ParametersOf(CallSignature signature, int given)
    {
        var parameters = signature.Parameters.Where(p => p.Kind != ParameterKind.Key)
            .Select(p => new Wanted(p.Name, p.Type, p.Kind == ParameterKind.Rest)).ToList();
        // With no start, the second argument of reduce is the items, of which the first is the start.
        if (signature.Name == "reduce" && given == 2 && parameters is [var f, var x, ..])
            return [f, x with { Name = "coll", Type = new UnionType(new NamedType("Seq", new TypeVariable("A")), TypeExpr.Nil) }];
        return parameters;
    }

    // What the types of the arguments settle of the variables in what is wanted of them.
    public static Func<TypeVariable, TypeExpr?> Settled(IEnumerable<(TypeExpr Wanted, TypeExpr Given)> arguments)
    {
        var bindings = new Bindings();
        foreach (var (wanted, given) in arguments) bindings.Match(wanted, given, new(given));
        return variable => bindings[variable.Name]?.Type;
    }

    private sealed class Bindings
    {
        private readonly Dictionary<string, Inferred> _found = new(StringComparer.Ordinal);

        // The variables that a queue has said, which nothing else widens: what is put must be of the queue's type.
        private readonly HashSet<string> _fixed = new(StringComparer.Ordinal);

        public Inferred? this[string variable] => _found.GetValueOrDefault(variable);

        // Whether a type has a variable that a queue has said what it is.
        public bool MentionsFixed(TypeExpr type) =>
            _fixed.Count > 0 && Variables(type).Any(v => _fixed.Contains(v) && !_found[v].Type.Equals(TypeExpr.Any));

        public TypeExpr Apply(TypeExpr type) =>
            TypeSubstitution.Of(type, v => _found.GetValueOrDefault(v.Name)?.Type ?? TypeExpr.Any);

        public void Forget(TypeExpr type) => TypeSubstitution.Of(type, v =>
        {
            _found.Remove(v.Name);
            return null;
        });

        // What a type says of the variables, given what is there.
        public void Match(TypeExpr wanted, TypeExpr given, Inferred origin)
        {
            if (wanted.Declared is { Arguments.Count: > 0 } asked && given.Declared is { } applied
                && SumTypes.SameDefinition(asked.Definition, applied.Definition))
            {
                foreach (var (one, other) in asked.Arguments.Zip(applied.Arguments)) Match(one, other, origin);
                return;
            }

            switch (wanted)
            {
                case TypeVariable variable:
                    if (given.Equals(TypeExpr.Any) || _fixed.Contains(variable.Name)) return;
                    var found = origin with { Type = given };
                    // A union that only comes of joining what is given is not one that the program declared.
                    _found[variable.Name] = _found.TryGetValue(variable.Name, out var held)
                        ? held with
                        {
                            Type = Unify.Join(held.Type, given), OwnChoices = HasOwnUnion(held) || HasOwnUnion(found),
                            Branched = held.Branched || found.Branched
                        }
                        : found;
                    break;
                case UnionType union:
                    // A nil that the union allows for says nothing of the variables.
                    if (given.Equals(TypeExpr.Nil) && union.Choices.Contains(TypeExpr.Nil)) return;
                    foreach (var choice in union.Choices.Where(c => !c.Equals(TypeExpr.Nil)))
                        Match(choice, TypeSubstitution.WithoutNil(given), origin);
                    break;
                case NamedType { Name: QueueValue.TypeName, Arguments: [TypeVariable queued] }:
                    if (TypeSubstitution.WithoutNil(given) is NamedType { Name: QueueValue.TypeName, Arguments: [var kept] })
                    {
                        _found[queued.Name] = origin with { Type = kept };
                        _fixed.Add(queued.Name);
                    }

                    break;
                case NamedType { Arguments: [var item] } container:
                    if (ItemsOf(given, container.Name) is { } items) Match(item, items, origin);
                    break;
                case NamedType { Name: "Map" or DictionaryTypes.Name, Arguments: [var key, var value] } map:
                    if (given is NamedType { Arguments: [var k, var v] } same && same.Name == map.Name)
                    {
                        Match(key, k, origin);
                        Match(value, v, origin);
                    }

                    break;
                case TupleType tuple when given is TupleType other && other.Items.Count == tuple.Items.Count:
                    for (var i = 0; i < tuple.Items.Count; i++) Match(tuple.Items[i], other.Items[i], origin);
                    break;
            }
        }
    }

    // What walking a value gives, or null where it cannot be told.
    private static TypeExpr? ItemsOf(TypeExpr type, string container) => type switch
    {
        // What a cell or a task holds is not walked.
        NamedType { Name: "Atom" or "TRef" or TypeNames.Task, Name: var holder } when holder != container => null,
        NamedType { Name: "String" } when container == "Seq" => new NamedType("Char"),
        NamedType { Arguments: [var item], Name: var name } when container == "Seq" || name == container => item,
        UnionType union when TypeSubstitution.WithoutNil(union) is var one && one != union => ItemsOf(one, container),
        // A loop that walks a list holds the list and then what rest gives.
        UnionType union when union.Choices.All(c => c is NamedType { Name: "List" or "Vector" or "Seq" or "LazySeq" }) =>
            union.Choices.Select(c => ItemsOf(c, container)).Aggregate(
                (all, item) => all is null || item is null ? null : Unify.Join(all, item)),
        _ => null
    };

    // arityJudged says that a function given for a fn type has its number of parameters judged against that type.
    private Inferred? Generically(string name, List<Wanted> parameters, TypeExpr? result, SExprBase[] arguments, List call,
        bool arityJudged = false)
    {
        var bindings = new Bindings();
        var wanted = arguments.Select((_, i) => i < parameters.Count && !parameters[i].IsRest
            ? parameters[i]
            : parameters.LastOrDefault(p => p.IsRest)).ToArray();

        // What is not a function is read first, as it says what a function is given.
        for (var i = 0; i < arguments.Length; i++)
        {
            if (wanted[i]?.Type is not { } type || FunctionOf(type) is not null || TypeOf(arguments[i]) is not { } given) continue;
            bindings.Match(type, given.Type, given);
        }

        // What a queue has said it holds is asked of what is given with it.
        for (var i = 0; i < arguments.Length; i++)
            if (wanted[i] is { Type: { } type } parameter && type is not NamedType { Name: QueueValue.TypeName }
                && bindings.MentionsFixed(type) && bindings.Apply(type) is var kept
                && TypeOf(arguments[i]) is { } given && Raises(arguments[i], given.Type, kept, given.Lookup) is { } raised)
                Report($"{name}: {parameter.Name} must be {Unify.Show(kept)}, but {Said(arguments[i])} is {Unify.Show(given.Type)}",
                    PositionOf(arguments[i], call), $"this is {Inference.Article(Unify.Show(given.Type))}", given,
                    "Put a value that the queue holds, or make the queue for another type with queue-of.", raised);

        // Whether a function given here is called with the items of another argument.
        var items = wanted.Any(w => w?.Type is { } other && ItemsOf(other, "Seq") is not null);
        for (var i = 0; i < arguments.Length; i++)
        {
            if (wanted[i]?.Type is not { } type || FunctionOf(type) is not { } function) continue;
            var (given, origin) = GivenTo(name, function, bindings, arguments, i);
            if (ResultOf(name, arguments[i], given, origin, call, items,
                    counted: function.Rest is null && function.Keys is null, arityJudged) is not { } gave)
            {
                // What it gives may be anything, so what else is bound to the variable says too little.
                bindings.Forget(function.Result);
                continue;
            }

            var asked = bindings.Apply(function.Result);
            if (!Unify.HasVariables(function.Result)
                && Raises(arguments[i], ImplicitConversion.Arriving(gave.Type, function.Result, Conversions), function.Result,
                    gave.Lookup) is { } raised)
                Report(
                    $"{name}: {parameters[i].Name} must give {Unify.Show(asked)}, but {Said(arguments[i])} gives {Unify.Show(gave.Type)}",
                    PositionOf(arguments[i], call), $"this gives {Unify.Show(gave.Type)}", gave,
                    asked.Equals(new NamedType("Boolean"))
                        ? "To ask whether there is a value, use some?."
                        : $"Give {name} a function that gives {Unify.Show(asked)}.", raised);
            else bindings.Match(function.Result, gave.Type, gave);
        }

        if (result is null) return null;
        if (result is TypeVariable variable && bindings[variable.Name] is null) return null;
        var type_ = bindings.Apply(result);
        if (type_.Equals(TypeExpr.Any)) return null;
        // With no start, and nothing to reduce, reduce gives nil.
        if (name == "reduce" && arguments.Length == 2 && !(TypeOf(arguments[1]) is { AtLeast: > 0 }))
            type_ = TypeSubstitution.Union(type_, TypeExpr.Nil);
        // The signature reads what an empty start holds, and not what the function puts in it.
        if (name == "reduce" && arguments.Length == 3 && StartsEmpty(arguments[1])
            && (Accumulated(call, 0)?.Type ?? AccumulatorOf(arguments[0])) is { } filled)
            type_ = filled;
        var from = OriginIn(result, bindings);
        // What is taken from a union that the program declared is still the program's, unless a predicate chose it,
        // which may have left only one of the choices.
        return new(type_, from?.Why ?? $"{name} gives {Unify.Show(type_)}", from?.At ?? default)
        {
            OwnChoices = from is { OwnChoices: true, Type: UnionType } && !parameters.Any(TakesPredicate),
            Branched = from?.Branched == true
        };
    }

    // The type that a written fn says its first parameter is of, which for reduce is what it has so far.
    private TypeExpr? AccumulatorOf(SExprBase function) =>
        function is List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda
        && BindingList.Items(lambda[1]) is [List first, ..] && TypeSyntax.IsAnnotated(first)
            ? source.ReadType(TypeSyntax.Split(first).Type, [])
            : null;

    private static Inferred? OriginIn(TypeExpr type, Bindings bindings) => type switch
    {
        TypeVariable v => bindings[v.Name],
        NamedType n => n.Arguments.Select(a => OriginIn(a, bindings)).FirstOrDefault(o => o is not null),
        UnionType u => u.Choices.Select(c => OriginIn(c, bindings)).FirstOrDefault(o => o is not null),
        _ => null
    };

    // A function whose result says nothing of any type, as filter takes.
    private static bool TakesPredicate(Wanted wanted) =>
        wanted.Type is { } type && FunctionOf(type) is { } function && !Unify.HasVariables(function.Result);

    private static FunctionType? FunctionOf(TypeExpr type) => type switch
    {
        FunctionType function => function,
        UnionType union => union.Choices.OfType<FunctionType>().FirstOrDefault(),
        _ => null
    };

    // What the function that a call takes is given. Over several collections, it is given an item of each.
    private (List<TypeExpr> Types, Inferred? Origin) GivenTo(string name, FunctionType function, Bindings bindings,
        SExprBase[] arguments, int at)
    {
        var types = function.Parameters.Select(bindings.Apply).ToList();
        if (name is "map" or "mapcat" && arguments.Length > at + 2)
            types = [.. arguments.Skip(at + 1).Select(a => TypeOf(a) is { } found ? ItemsOf(found.Type, "Seq") ?? TypeExpr.Any : TypeExpr.Any)];
        var origin = function.Parameters.Select(p => p is TypeVariable v ? bindings[v.Name] : null).LastOrDefault(o => o is not null);
        return (types, origin);
    }

    // The type that a parameter of a written function takes, where it is given to a call that says.
    public Inferred? ParameterOf(List call, int argument, int parameter)
    {
        var arguments = call.Rest.ToArray();
        if (call.First is not Symbol head) return null;
        if (argument == 1 && head.Name is "swap!" or "commute!" or "send" or "send-off" && source.IsLanguage(head))
            return GivenByCell(arguments, parameter);
        if (source.Delegates(call).FirstOrDefault(d => d.Argument == argument) is { } taken)
            return parameter < taken.Function.Parameters.Count && taken.Function.Parameters[parameter] is var said
                && !said.Equals(TypeExpr.Any)
                    ? new(said, $"{head.Name} calls it with {Article(Unify.Show(said))}")
                    : null;
        if (source.CalleeOf(head) is not { } callee) return null;
        var parameters = callee switch
        {
            Callable.Program { Closure: var closure } => ParametersOf(closure),
            Callable.Library { Signature: var signature } => ParametersOf(signature, arguments.Length),
            _ => null
        };
        // What reduce has so far may be what the function gave last, which is not known yet.
        if (head.Name == "reduce" && parameter == 0)
            return callee is Callable.Library ? Accumulated(call, argument) : null;
        if (parameters is null || argument >= parameters.Count || parameters[argument].Type is not { } type
            || FunctionOf(type) is not { } function)
            return null;

        var bindings = new Bindings();
        for (var i = 0; i < arguments.Length && i < parameters.Count; i++)
            if (parameters[i].Type is { } other && FunctionOf(other) is null && TypeOf(arguments[i]) is { } given)
                bindings.Match(other, given.Type, given);
        var (types, origin) = GivenTo(head.Name, function, bindings, arguments, argument);
        if (parameter >= types.Count || types[parameter].Equals(TypeExpr.Any)) return null;
        var items = arguments.Length > argument + 1 ? $", an item of {Said(arguments[^1])}" : "";
        return new(types[parameter], $"this is {Article(Unify.Show(types[parameter]))}{items}", origin?.At ?? default);
    }

    // The function that swap! or send is given takes what the cell holds, then the further arguments.
    private Inferred? GivenByCell(SExprBase[] arguments, int parameter)
    {
        if (parameter > 0)
            return parameter + 1 < arguments.Length && TypeOf(arguments[parameter + 1]) is { } further
                ? further with { Type = SumTypes.Widened(further.Type) }
                : null;
        var target = arguments[0];
        if (DeclaredHeld(target) is { } held)
            return held with { Why = $"{Said(target)} holds {Unify.Show(held.Type)}" };
        return target is Symbol name ? CellOf(name) : null;
    }

    // counted says whether given holds every argument of the call, and not only those before "&" or "&key".
    private Inferred? ResultOf(string caller, SExprBase written, List<TypeExpr> given, Inferred? origin, List call,
        bool items, bool counted, bool arityJudged)
    {
        // Whether the number of arguments that the function takes is to be judged here.
        var judged = counted && !arityJudged && Calls(caller, given, call);
        switch (written)
        {
            case KeywordValue key when given is [var target] && !target.Equals(TypeExpr.Any):
                return Field(key, new(target, origin?.Why, origin?.At ?? default), call.Rest.Last(), PositionOf(written, call));
            case List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda:
                // Where it takes the wrong type, what its body gives is not judged as well.
                return (!judged || TakesHowMany(caller, lambda, given.Count, call))
                    && TakesWhatIsGiven(caller, lambda, given, origin, items) ? TypeOf(lambda.Last()) : null;
            case Symbol symbol when source.CalleeOf(symbol) is { } callee:
                // The parameters of one that takes another number say nothing of what it would be given.
                if (judged && callee is Callable.Program { Closure: var own }
                    && !TakesHowMany(caller, symbol, own, given.Count, call))
                    return null;

                return ResultOfNamed(caller, symbol, callee, given, origin, call, items);
            case Symbol symbol when HeldAs(symbol) is { } held:
                if (Calls(caller, given, call))
                {
                    if (!counted || CountFits(caller, symbol.Name, Evaluator.HeldCounts(held), given.Count,
                            PositionOf(symbol, call), $"change the type of {symbol.Name}",
                            source.DeclaredAs(symbol)?.At ?? default))
                        for (var i = 0; i < given.Count; i++)
                            if ((i < held.Parameters.Count ? held.Parameters[i] : held.Rest) is { } type)
                                ReportGiven(caller, symbol.Name, symbol, type, given[i], origin, PositionOf(symbol, call), items);
                }

                return HeldResult(symbol, held);
            case Symbol symbol:
                return judged && !TakesAsWritten(caller, symbol, given.Count, call)
                        ? null
                        : source.ResultOf(symbol);
            default:
                return null;
        }
    }

    // The fn type that a run holds what a name means to, which is the one that the name is itself declared with. What
    // comes from a collection is not held to one (ADR 0014).
    public FunctionType? HeldAs(Symbol name) =>
        source.DeclaredAs(name) is { } declared ? Mismatch.Held(declared.Type) as FunctionType : null;

    private static Inferred? HeldResult(Symbol name, FunctionType? held) =>
        held is { Result: var result } && KeptType.Asks(result)
            ? new(result, $"{name.Name} is declared to give {Unify.Show(result)}") { OwnChoices = true }
            : null;

    // False, and reported, where a function given to a call takes another number of arguments than it is called with.
    private bool CountFits(string caller, string called, (int Least, int Most) takes, int given, SourcePosition at,
        string otherwise, SourcePosition declared = default)
    {
        if (given >= takes.Least && given <= takes.Most) return true;
        var wanted = Evaluator.CountOfArguments(Evaluator.ArgumentRange(takes.Least, takes.Most));
        var passed = Evaluator.Arguments(given);
        Report($"{caller}: {called} takes {wanted}, but is called with {passed}", at,
            $"this is called with {passed}", new Inferred(TypeExpr.Any, null, declared),
            $"Give {caller} a function that takes {passed}, or {otherwise}.",
            headline: $"`{called}` takes {wanted}, not {given}");
        return false;
    }

    // swap! and the like call their function with what the cell holds and then the rest of what they are given. send to
    // a process takes a message and no function, so a send is judged only where its target is known to be an agent.
    private void JudgeCellFunction(string caller, List call)
    {
        if (caller == "send" && !(TypeOf(call[1]) is { } target
                && TypeSubstitution.WithoutNil(target.Type) is NamedType { Name: "Agent" }))
            return;
        var given = call.Count - 2;
        switch (call[2])
        {
            case List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda:
                TakesHowMany(caller, lambda, given, call);
                break;
            case Symbol name when source.CalleeOf(name) is Callable.Program { Closure: var own }:
                TakesHowMany(caller, name, own, given, call);
                break;
            case Symbol name when source.CalleeOf(name) is null && HeldAs(name) is null:
                TakesAsWritten(caller, name, given, call);
                break;
        }
    }

    private bool TakesHowMany(string caller, Symbol name, ClosureValue closure, int given, List call) =>
        CountFits(caller, name.Name, closure.Arity, given, PositionOf(name, call), $"change the parameters of {name.Name}");

    // The same of one that declares no types, which is read from how it is written.
    private bool TakesAsWritten(string caller, Symbol name, int given, List call) =>
        IsAssigned(name) || source.DefinitionOf(name) is not { First: Symbol head } form
        || form.Count <= DefnLayout.ParametersAt(form)
        || TextDefinition.Parameters(form, Evaluator.Unprefixed(head.Name)) is not List written
        || CountFits(caller, name.Name, CallSignature.Of(name.Name, written.Select(p => p.ToSyntax())).Arity, given,
            PositionOf(name, call), $"change the parameters of {name.Name}");

    private bool TakesHowMany(string caller, List lambda, int given, List call) =>
        BindingList.Items(lambda[1]) is not { } written
        || CountFits(caller, "the fn", CallSignature.Of("the fn", written.Select(p => p.ToSyntax())).Arity, given,
            PositionOf(lambda, call), "change its parameters");

    // A function written in place is judged as a named one is.
    private bool TakesWhatIsGiven(string caller, List lambda, List<TypeExpr> given, Inferred? origin, bool items)
    {
        if (BindingList.Items(lambda[1]) is not { } written) return true;
        var parameters = Evaluator.ByPlace(written).ToList();
        var takes = true;
        for (var i = 0; i < given.Count && i < parameters.Count; i++)
        {
            if (parameters[i] is not List annotated || !TypeSyntax.IsAnnotated(annotated)
                || source.ReadType(TypeSyntax.Split(annotated).Type, []) is not { } type)
                continue;
            takes &= ReportGiven(caller, "the fn", annotated, type, given[i], origin, annotated.Position, items);
        }

        return takes;
    }

    // False where what is given does not fit.
    private bool ReportGiven(string caller, string called, SExprBase site, TypeExpr type, TypeExpr given, Inferred? origin, SourcePosition at,
        bool items)
    {
        if (Unify.HasVariables(type)
            || Raises(site, ImplicitConversion.Arriving(given, type, Conversions), type, declared: origin?.Stated == true) is not { } raised)
            return true;
        Report(
            $"{caller}: {called} takes {Article(Unify.Show(type))}, but is given {Article(Unify.Show(given))}",
            at, items ? "this is called with each item" : $"this is called with {Article(Unify.Show(given))}",
            new Inferred(given, origin?.Why, origin?.At ?? default),
            items
                ? $"Give {caller} items of {Unify.Show(type)}, or a function that takes {Article(Unify.Show(given))}."
                : $"Give {caller} a function that takes {Article(Unify.Show(given))}.", raised,
            $"`{caller}` gives {Article(Unify.Show(given))} to a function that takes {Article(Unify.Show(type))}");
        return false;
    }

    // sort-by's signature says nothing of what its key is given, which is each item.
    private void JudgeKey(SExprBase key, SExprBase collection, List call)
    {
        if (TypeOf(collection) is not { } whole || ItemsOf(whole.Type, "Seq") is not { } item) return;
        if (key is List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda)
        {
            if (TakesHowMany("sort-by", lambda, 1, call))
                TakesWhatIsGiven("sort-by", lambda, [item], whole, true);
        }
        else if (key is Symbol name && source.CalleeOf(name) is Callable.Program { Closure: var own }
                 && TakesHowMany("sort-by", name, own, 1, call)
                 && ParameterAt(TakenBy(name), 0) is { } taken)
            ReportGiven("sort-by", name.Name, name, taken.Type, item, whole, PositionOf(name, call), true);
        else if (key is Symbol untyped && source.CalleeOf(untyped) is null)
            TakesAsWritten("sort-by", untyped, 1, call);
    }

    private Inferred? ResultOfNamed(string caller, Symbol name, Callable callee, List<TypeExpr> given, Inferred? origin, List call,
        bool items)
    {
        var parameters = callee switch
        {
            Callable.Program { Closure: var closure } => ParametersOf(closure),
            Callable.Library { Signature: var signature } => ParametersOf(signature, given.Count),
            _ => null
        };
        var result = callee switch
        {
            Callable.Program { Closure: var closure } => closure.Returns?.Type ?? (closure.IsAsync ? null : source.ResultOf(name)?.Type),
            Callable.Library { Signature: var signature } => signature.Result,
            Callable.Constructor made => made.Record,
            _ => null
        };
        var bindings = new Bindings();
        for (var i = 0; parameters is not null && i < given.Count; i++)
        {
            var parameter = i < parameters.Count && !parameters[i].IsRest ? parameters[i] : parameters.LastOrDefault(p => p.IsRest);
            if (parameter?.Type is not { } type) continue;
            var from = new Inferred(given[i], origin?.Why, origin?.At ?? default) 
                { OwnChoices = origin?.OwnChoices == true, Branched = origin?.Branched == true };
            if (callee is Callable.Program || callee is Callable.Library && Calls(caller, given, call))
                ReportGiven(caller, name.Name, name, type, given[i], origin, PositionOf(name, call), items);
            bindings.Match(type, given[i], from);
        }

        // What an async function gives to a call is a task, which is not said here.
        if (result is null || callee is Callable.Program { Closure.IsAsync: true }) return null;
        var gives = bindings.Apply(result);
        return gives.Equals(TypeExpr.Any) ? null : new(gives, $"{name.Name} returns {Unify.Show(gives)}");
    }

    // With no start, reduce does not call the function for a collection of one item or none.
    private static bool Calls(string caller, List<TypeExpr> given, List call) =>
        caller != "reduce" || given.Count != 2 || call.Count != 3
        || call[2] is not (VectorValue { Items.Length: <= 1 } or List { Count: 1 or 2, First: Symbol { Name: "list" } });

    private Inferred? Field(KeywordValue key, Inferred target, SExprBase written, SourcePosition at)
    {
        var type = TypeSubstitution.WithoutNil(target.Type);
        // A key of nil is nil, and so is a key that may be left out.
        var absent = HoldsNil(target.Type);
        TypeExpr Read(TypeExpr held) => absent ? TypeSubstitution.Union(held, TypeExpr.Nil) : held;
        if (Intersection.ShapeIn(type) is { } shape)
        {
            if (shape.Entries.FirstOrDefault(e => e.Key == key.Name) is not { } entry) return null;
            var left = entry.Optional && !HoldsNil(entry.Type);
            var field = new Inferred(Read(left ? TypeSubstitution.Union(entry.Type, TypeExpr.Nil) : entry.Type), target.Why, target.At) { OwnChoices = target.OwnChoices, Branched = target.Branched };
            // Where nil comes only of a target that a lookup gave, it is that lookup's.
            return absent && target.Lookup && !left && !HoldsNil(entry.Type) ? LookedUpNil(field) : field;
        }
        var cases = Members(type).Select(CaseOf).ToList();
        if (cases.Count == 0 || cases.Any(c => c is null)) return null;
        var lacking = cases.Where(c => c!.Fields.All(f => f.Name != key.Name)).Select(c => c!).ToList();
        if (lacking.Count > 0)
        {
            var all = cases.SelectMany(c => c!.Fields.Select(f => f.Name)).Distinct().ToList();
            var near = Suggest.Similar(key.Name, all).Select(n => ":" + n).ToList();
            var names = Suggest.Join([.. lacking.Select(c => c.Name)], "and");
            var hint = Suggest.DidYouMean(near);
            if (cases is [{ } only])
                Report($"{only.Name} has no key :{key.Name}", at, $"{Said(written)} is {Article(only.Name)}", target,
                    hint ?? (all.Count == 0
                        ? $"{only.Name} has no keys."
                        : $"{only.Name} has {Suggest.Join([.. all.Select(f => ":" + f)])}."));
            else
            {
                var said = Said(written);
                var message = $"{names} {(lacking.Count == 1 ? "has" : "have")} no key :{key.Name}";
                // Where no case has it, running always throws, and no test of the case would help.
                if (lacking.Count == cases.Count)
                    Report(message, at, $"nothing that {said} can be has :{key.Name}", target,
                        hint ?? (all.Count == 0
                            ? "None of its cases has keys."
                            : $"Its cases have {Suggest.Join([.. all.Select(f => ":" + f)], "and")}."));
                else
                    MayLackKey(message, at, $"{said} may be {Article(lacking[0].Name)}, which has no :{key.Name}",
                        target, hint ?? $"Take {said} apart with match, or ask with {lacking[0].Name}? first.");
            }

            return null;
        }

        var held = cases.Select(c => c!.Fields.First(f => f.Name == key.Name)).ToList();
        if (held.Any(f => f.Type.Equals(TypeExpr.Any))) return null;
        var joined = held.Select(f => f.Type).Aggregate(Unify.Join);
        if (joined.Equals(TypeExpr.Any)) return null;
        if (cases is [{ } single] && !absent) return new(joined, $"{single.Name}'s {key.Name} is declared {joined}", held[0].At) { OwnChoices = true };
        var read = Read(joined);
        var found = new Inferred(read, $"{key.ToSyntax()} of {Said(written)} is {Unify.Show(read)}") { OwnChoices = true };
        return absent && target.Lookup && !HoldsNil(joined) ? LookedUpNil(found) : found;
    }

    private sealed record Case(string Name, IReadOnlyList<(string Name, TypeExpr Type, SourcePosition At)> Fields);

    // The one constructor that a type is of, with what its fields hold, or null where it is of none.
    private static Case? CaseOf(TypeExpr type)
    {
        if (type is DeclaredType { IsRecord: true } record)
            return new(record.Name,
                [.. record.Fields.Select(f => (f.Name, DeclaredIn(record, f, record.Arguments), f.At))]);
        if (type.Declared is not { Definition: { Kind: not TypeDefKind.Choice } definition } use
            || definition.Case(use.CaseName ?? definition.Name) is not { } made)
            return null;
        return new(made.Name,
            [.. made.Fields.Select(f => (f.Name, FieldType(f.Type, definition, made, use.Arguments), default(SourcePosition)))]);
    }

    // What the sum that the record is a case of is applied to in a value of this type.
    private static IReadOnlyList<TypeExpr> ArgumentsIn(TypeExpr value, DeclaredType record) =>
        record.Declared is { } use ? ArgumentsOf(value, use.Definition) : [];

    // A case of a sum is read with its fields untyped, so their types come from the declaration.
    private static TypeExpr DeclaredIn(DeclaredType record, RecordField field, IReadOnlyList<TypeExpr> arguments) =>
        record.Declared is { Definition: { Kind: TypeDefKind.Sum } sum } use
        && sum.Case(use.CaseName ?? sum.Name) is { } made
        && made.Fields.FirstOrDefault(f => f.Name == field.Name) is { } declared
            ? FieldType(declared.Type, sum, made, arguments)
            : field.Type;

    private static SourcePosition PositionOf(SExprBase written, List call) =>
        written.Position.IsKnown ? written.Position : call.Position;

    private static string Said(SExprBase code) => Blame.ShownWithin(code, 60);

    // "an Order", but "a sequence" and "(or ...)" as they are.
    internal static string Article(string type) =>
        type.StartsWith('(') || type.StartsWith("a ", StringComparison.Ordinal) || type == "nil"
            ? type
            : ("AEIOU".Contains(char.ToUpperInvariant(type[0])) ? "an " : "a ") + type;
}
