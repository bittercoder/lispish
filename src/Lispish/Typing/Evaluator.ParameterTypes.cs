using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Lispish;

// The type declared for one parameter, or for a name that def binds.
internal sealed record DeclaredParameter(string Name, TypeExpr Type, string Written, SourcePosition At)
{
    // Whether the value was made by new just there, so that it is of the class itself.
    public bool Exact { get; init; }

    // What found the type where none was declared, as a matches? or the pattern of a match, or null.
    public string? FoundBy { get; init; }

    public Admission? Admission { get; init; }

    // The declaration of the name that this is a copy of, as a let or a match makes.
    public DeclaredParameter? CopyOf { get; init; }

    // Whether a union in the type was worked out from what the program declared.
    public bool OwnChoices { get; init; }

    // Whether branches made the type, so that only its choices count as declared.
    public bool Branched { get; init; }

    // Whether this is a parameter of a built-in, which a program cannot declare another way.
    public bool BuiltIn { get; init; }

    // Whether what is known by this is what a lookup gave.
    public bool Lookup { get; init; }

    // The protocol whose signature this is part of.
    public string? Protocol { get; init; }

    // Why the type is what it is, where it was worked out and not declared.
    public string? Why { get; init; }

    // The type as a signature writes it. An error says "a list" of a (List A), which cannot be written.
    public string InSignature => Type is not MatchType && Unify.HasVariables(Type) ? Type.ToString() : Written;
}

// The declared types of a function's parameters, in step with them, and the scope their tests are run in.
internal sealed record ParameterTypes(ImmutableArray<DeclaredParameter?> Each, Environment Scope)
{
    // What recur checks against, made the first time it goes round.
    public ParameterTypes? Recurring { get; set; }

    // By identity: a function's hash includes this, and must not change when Recurring is filled in.
    public bool Equals(ParameterTypes? other) => ReferenceEquals(this, other);

    public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);
}

public sealed partial class Evaluator
{
    // The names of the unions that defunion has made of records.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _unionTypes = new();

    // The declarations of unions, by module and name.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Space, string Name), TypeDef> _sums = new();

    // What a name means within a declaration, where one that means nothing is kept as written.
    private TypeExpr MeaningIn(Symbol symbol, Environment env) =>
        TypeWithoutRunning(symbol, env) ?? new NamedType(symbol.Name);

    // (%union-def 'Name<A> '((case field...)...) case?...) keeps what a union of records declares, as it is written.
    private void DeclareSum(Symbol written, List cases, IReadOnlyList<RecordType> records)
    {
        var (name, parameters) = GenericName.Split(written.Name);
        var env = records[0].Scope!;
        CheckInstances(cases, parameters, env);
        var sum = TypeDef.Sum(env.ModuleName ?? "", name, parameters, () => TypeDefs.Cases(
            cases, parameters, symbol => MeaningIn(symbol, env), keyword => ConstraintNamedBy(keyword, env)));
        foreach (var record in records) record.Sum = sum;
        sum.OwnTest = env.TryLookup(name + "?", out var test) ? test : null;
        _sums[(sum.Module, name)] = sum;
        env.DefineDeclaration(name, sum);
    }

    // A field may name a union that the file declares further down, so their names are noted before any of it runs.
    private void DeclareAhead(IEnumerable<SExprBase> forms, Environment env)
    {
        foreach (var form in forms)
            if (form is List { Count: > 2, First: Symbol { Name: "defunion" } } union && union[1] is Symbol written)
            {
                var (name, variables) = GenericName.Split(written.Name);
                var cases = union.Skip(2).OfType<List>().Where(c => c is { IsEmpty: false, First: Symbol }).ToList();
                // Only a union of records that has a name of its own becomes one: a lone case named as it is, is it.
                if (cases.Count == 0 || cases is [{ First: Symbol only }] && only.Name == name) continue;
                var key = (env.ModuleName ?? "", name);
                _pendingUnions.TryAdd(key, true);
                if (variables.Count > 0) _genericUnions.TryAdd(key, variables);
            }
    }

    /// <summary>
    /// The declaration that a type name leads to where the REPL's input is evaluated, as the code that has run declared it;
    /// null where the name is of no declared type.
    /// </summary>
    internal TypeDef? DeclarationNamed(string name) =>
        (TypeWithoutRunning(new Symbol(name), _replScope ?? _global) is { } type ? TypeDefs.Of(type)?.Definition : null)
        ?? (DotNet.TryFindType(ExpandAliases(name, _replScope ?? _global), out var found) ? DeclarationOf(found) : null);

    // The declaration that a .NET type carries. One that cannot be read is said once, and the type is what .NET says.
    internal TypeDef? DeclarationOf(Type type)
    {
        var read = TypeSchema.Declaration(type);
        if (read.Problem is { } problem && _toldSchemas.TryAdd(type.FullName ?? type.Name, true)) TypeWarning(problem);
        return read.Value;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _toldSchemas = new();

    /// <summary>
    /// Told, once for each .NET type, that what it says of its Lispish type cannot be read. By default this is written
    /// to standard error.
    /// </summary>
    public Action<string> TypeWarning { get; set; } = message => Console.Error.WriteLine("Warning: " + message);

    private bool IsUnionName(string name, Environment env) =>
        _unionTypes.ContainsKey(name) && env.TryLookup(name + "?", out _);

    internal IEnumerable<string> UnionNames() => _unionTypes.Keys;

    // Every type that a parameter written here can name without saying where it is from.
    internal IEnumerable<(string Name, string? Space, string Kind)> TypesInScope(Environment env)
    {
        var found = new Dictionary<string, (string? Space, string Kind)>(StringComparer.Ordinal);
        foreach (var name in BuiltInType.All.Keys) found[name] = ("lispish", "built-in");
        foreach (var name in env.AliasNames())
            if (env.TryLookupAlias(name, out var full) && DotNet.TryFindType(full, out var type))
                found[name] = (type.Namespace, TypesForm.KindOf(type));
        // But for the records that the language makes for itself.
        foreach (var name in env.TypeNames().Except(_core.TypeNames())) found[name] = (null, "record");
        foreach (var name in _unionTypes.Keys)
            if (IsUnionName(name, env)) found[name] = (null, "union");
        foreach (var name in _protocolTypes.Keys)
            if (env.TryLookup(name, out var value) && value is ProtocolValue) found[name] = (null, "protocol");
        foreach (var name in _aliasedTypes.Keys)
            if (env.TryLookup(name, out var value) && value is TypeAliasValue && MayName(name, value, env)) found[name] = (null, "alias");
        return found.Select(t => (t.Key, t.Value.Space, t.Value.Kind));
    }

    // The types that the session has declared, which are not from .NET or built in. A class, interface, enum or
    // exception is an alias of the .NET type that was made for it.
    internal IEnumerable<(string Name, string? Space, string Kind)> ProgramTypesInScope()
    {
        var env = _replScope ?? _global;
        return TypesInScope(env).Where(t => t.Space is null
            ? t.Kind == "union" || TakenInSession(t.Name)
            : !_core.TryLookupAlias(t.Name, out _) && env.TryLookupAlias(t.Name, out var full)
              && DotNet.TryFindType(full, out var type) && DotNet.IsProgramMade(type));
    }

    // The scope of a loaded module, the program's own before a package's.
    internal Environment? ModuleScope(string name) => ModuleNamed(name)?.Scope;

    // The types among what a module exports, or null if no module of the name has been loaded.
    internal IEnumerable<(string Name, string? Space, string Kind)>? TypesExported(string name)
    {
        Module? module;
        // The program's own module of a name comes before a package's.
        lock (_gate)
            module = _required.Values.Select(r => r.Module).Where(m => m?.Name == name)
                .OrderBy(m => PackagePath.Is(m!.Path)).FirstOrDefault();
        // Every module sees the built-in types, and a union may be exported by its test alone.
        return module is null ? null : TypesInScope(module.Scope).Where(t => module.Types.ContainsKey(t.Name)
            || t.Kind != "built-in" && module.Exports.ContainsKey(t.Name)
            || t.Kind == "union" && (module.Declarations.ContainsKey(t.Name) || module.Exports.ContainsKey(t.Name + "?")));
    }

    private void DefineTypeForms()
    {
        DefineNotedUnions();
        DefineBuiltin("%union-declare", args =>
        {
            var declared = (((StringValue)args[0]).Value, ((StringValue)args[1]).Value);
            _pendingUnions[declared] = true;
            _unions.TryRemove(declared, out _);
            return NilValue.Instance;
        });
        DefineBuiltin("%record?", args => Boolean(args[0] is RecordValue));
        // What str writes as Lispish does, rather than by its own ToString: most records, and a defenum's values.
        DefineBuiltin("%written-by-lispish?", args => Boolean(args[0] is RecordValue { Type.OwnText: false }
            || args[0] is DotNetObject { Value: System.Enum value } && DotNet.IsDefinedEnum(value.GetType())));
        DefineBuiltin("%field", args =>
        {
            var record = (RecordValue)args[0];
            return record.Values[record.Type.Fields.IndexOf(((StringValue)args[1]).Value)];
        });
        DefineBuiltin("%union-type", args =>
        {
            var name = ((StringValue)args[0]).Value;
            var cases = args.Skip(1).Select(test => ((BuiltinFunction)test).Tests!).ToImmutableArray();
            if (cases.Length > 0)
            {
                var key = (Space: cases[0].Space ?? "", name);
                _pendingUnions.TryRemove(key, out _);
                var union = new RecordUnion(name, cases[0].Space, cases);
                foreach (var each in cases) each.Union = union;
                _unions[key] = union;
            }
            _unionTypes[((StringValue)args[0]).Value] = true;
            return NilValue.Instance;
        });
        DefineBuiltin("%union-members", args =>
        {
            Define(new List([]), "defunion", () =>
            {
                try
                {
                    foreach (var test in args) ((BuiltinFunction)test).Tests!.ClrType();
                }
                catch
                {
                    // The cases are already defined, so none of them may be made without the members.
                    foreach (var test in args) ((BuiltinFunction)test).Tests!.MembersFailed = true;
                    throw;
                }
            });
            return NilValue.Instance;
        });
        DefineBuiltin("%union-def", args =>
        {
            DeclareSum((Symbol)args[0], (List)args[1], [.. args.Skip(2).Select(test => ((BuiltinFunction)test).Tests!)]);
            return NilValue.Instance;
        });
        DefineBuiltin("%union-generics", args => UnionGenerics(args[0], args[1], args[2] is StringValue module ? module.Value : ""));
        DefineBuiltin("%matches", args => Boolean(Matches(args[0], args[1], ((StringValue)args[2]).Value)));
        DefineBuiltin("%sized-type?", args =>
        {
            _expansionAsked = true;
            var type = ReadType(args[0], _expandingIn ?? _global);
            return Boolean(type is NamedType named && Sizes.Named(named.Name) != IntSize.None);
        });
        DefineBuiltin("type-of", args => args is [var value]
                ? TypeOf(value)
                : throw EvalException.Misused("type-of expects (type-of value)"),
            signature: ["value"],
            doc: "The name of the value's type, such as Integer, String, a record's name or a .NET type's. That of nil is nil.");
    }

    // The variables of each union that was declared with them, by module and name.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(string Space, string Name), IReadOnlyList<string>>
        _genericUnions = new();

    // The union's name without its variables, and its cases with Any where a field's type mentions one.
    private List UnionGenerics(SExprBase written, SExprBase cases, string module)
    {
        if (written is not Symbol symbol) return Pair(written, cases);
        var (name, variables) = GenericName.Split(symbol.Name);
        // What a case says it makes is checked here and kept by %union-def; the case's record takes its fields alone.
        if (cases is List written0) cases = WithoutInstances(written0, name, variables);
        if (variables.Count == 0)
        {
            if (!_checking) _genericUnions.TryRemove((module, name), out _);
            return Pair(written, cases);
        }

        if (!_checking) _genericUnions[(module, name)] = variables;

        SExprBase Erased(SExprBase type) => type switch
        {
            Symbol s when variables.Contains(s.Name) => new Symbol("Any") { Position = s.Position },
            List { IsEmpty: false } list => BindingList.Build([.. list.Select(Erased)], list.Position),
            VectorValue vector => new VectorValue([.. vector.Items.Select(Erased)]) { Position = vector.Position },
            MapValue map => map with { Items = map.Items.ToImmutableDictionary(e => e.Key, e => Erased(e.Value), map.Items.KeyComparer) },
            _ => type
        };
        SExprBase Field(SExprBase field) => field is List annotated && TypeSyntax.IsAnnotated(annotated)
            ? WithType(annotated, TypeSyntax.TypeAt([.. annotated]) + 1)
            : field;
        SExprBase WithType(List annotated, int at) =>
            BindingList.Build([.. annotated.Select((item, i) => i == at ? Erased(item) : item)], annotated.Position);
        SExprBase Case(SExprBase each) => each is List { IsEmpty: false, First: Symbol } list
            ? BindingList.Build([list.First, .. list.Rest.Select(Field)], list.Position)
            : each;

        return Pair(GenericName.Bare(symbol), cases is List all ? BindingList.Build([.. all.Select(Case)], all.Position) : cases);

        static List Pair(SExprBase name, SExprBase cases) => new([name, cases]);
    }

    private static List WithoutInstances(List cases, string union, IReadOnlyList<string> variables)
    {
        var found = false;
        var left = cases.Select(each =>
        {
            if (each is not List { IsEmpty: false, First: Symbol caseName } list) return each;
            var parts = list.Where(p => !MetaClause.Is(p)).ToArray();
            var at = Array.FindIndex(parts, p => p is KeywordValue { Name: "as" });
            if (at < 0) return each;
            var usage = variables.Count == 0
                ? $"(defunion {union}<A> ({caseName.Name} ... :as ({union} Integer)) ...)"
                : $"({caseName.Name} ... :as ({union} {string.Join(' ', variables.Select(_ => "Integer"))}))";
            if (variables.Count == 0)
                throw BadInstance($"defunion: only a union with type parameters has cases that say what they make, and {union} has none",
                    parts[at], list, "this union has no type parameters", $"Name the parameters, as in {usage}, or remove the :as.");
            if (at != parts.Length - 2)
                throw BadInstance("defunion: :as and one type are written last in a case", parts[at], list,
                    "this is not at the end of the case", $"Write the case as {usage}.");
            if (parts[^1] is not List { First: Symbol head } instance || head.Name != union
                || instance.Count != variables.Count + 1)
                throw BadInstance(
                    $"defunion: what the case {caseName.Name} makes is written ({union} {string.Join(' ', variables)}) with a type for each, not {parts[^1].ToSyntax()}",
                    parts[^1], list, "this is not an instance of the union", $"Write the case as {usage}.");
            found = true;
            return BindingList.Build([.. parts[..^2], .. list.Where(MetaClause.Is)], list.Position);
        }).ToArray();
        return found ? (List)BindingList.Build(left, cases.Position) : cases;
    }

    private static EvalException BadInstance(string message, SExprBase at, List form, string label, string hint) =>
        new(message, at.Position.IsKnown ? at.Position : form.Position)
        {
            Explain = _ => new Diagnostic("Bad case type") { Primary = new Label(default, label), Hint = hint }
        };

    // The types that the cases' :as give the union, which have to be known where it is declared.
    private void CheckInstances(List cases, IReadOnlyList<string> parameters, Environment env)
    {
        foreach (var each in cases)
            if (each is List { IsEmpty: false, First: Symbol } list && TypeDefs.SplitCase(list).As is List instance)
                foreach (var argument in instance.Rest)
                    TypeSyntax.Read(argument, symbol => parameters.Contains(symbol.Name)
                        ? new TypeVariable(symbol.Name)
                        : TypeNamedBy(symbol, env), name => ConstraintNamedBy(name, env));
    }

    internal static SExprBase TypeOf(SExprBase value) => value switch
    {
        NilValue => value,
        ByteValue => new Symbol("Byte"),
        IntValue { Size: not IntSize.None and var size } => new Symbol(size.ToString()),
        TypeAliasValue => new Symbol("Type"),
        IntValue or BigIntValue => new Symbol("Integer"),
        FloatValue => new Symbol("Single"),
        CharacterValue => new Symbol("Char"),
        MapValue => new Symbol("Map"),
        VectorValue => new Symbol("Vector"),
        SetValue => new Symbol("Set"),
        LazySeq => new Symbol("LazySeq"),
        ConsSequence or VectorTail or FrameRows => new Symbol("Seq"),
        List => new Symbol("List"),
        RecordValue record => new Symbol(record.Type.Name),
        DotNetObject { Value: { } held } => new Symbol(DotNet.NameOf(held.GetType())),
        ClosureValue or BuiltinFunction or GenericFunction => new Symbol("Function"),
        AtomCell => new Symbol("Atom"),
        TRefCell => new Symbol("TRef"),
        QueueValue => new Symbol(QueueValue.TypeName),
        PidValue => new Symbol("Pid"),
        RefValue => new Symbol("Ref"),
        ChanValue => new Symbol("Chan"),
        AgentCell => new Symbol("Agent"),
        _ => new Symbol(Blame.TypeName(value))
    };

    // The values of the set or enum that is written, or null for a type with neither.
    internal IReadOnlyList<TypeValue>? ValuesOf(SExprBase written, Environment env) =>
        ReadType(written, env) is var type && type is ValuesType set
            ? set.Values
            : ChoicesOf(type);

    private TypeExpr ReadType(SExprBase written, Environment env) => written is Symbol symbol
        ? PlainType(symbol, env) ?? ReadWritten(written, env)
        : ReadOnce(written, env).Type;

    private TypeExpr ReadWritten(SExprBase written, Environment env) =>
        TypeSyntax.Read(written, symbol => TypeNamedBy(symbol, env), name => ConstraintNamedBy(name, env));

    // The last reading of a compound type, and the names that the reading looked up.
    private sealed record CachedType(TypeExpr Type, (Symbol Name, TypeExpr Meant)[]? Names)
    {
        public DeclaredParameter? Declared { get; set; }
    }

    private readonly ConditionalWeakTable<SExprBase, CachedType> _typesRead = new();

    // expect reads its type each time that it is run. What was read is kept where each name in it is a built-in type's,
    // and answers again for as long as nothing gives one of them another meaning. A constraint of the program's own, or
    // any other name, is looked up each time.
    private CachedType ReadOnce(SExprBase written, Environment env)
    {
        if (!_typesRead.TryGetValue(written, out var kept)) return ReadAndKeep(written, env);
        // Without names, the type is one that has to be read each time.
        if (kept.Names is null) return new CachedType(ReadWritten(written, env), null);
        return StillMean(kept.Names, env) ? kept : ReadAndKeep(written, env);
    }

    // Separate from ReadOnce, so that a type that is kept allocates no closure.
    private CachedType ReadAndKeep(SExprBase written, Environment env)
    {
        var names = new System.Collections.Generic.List<(Symbol, TypeExpr)>();
        var keeps = true;
        var type = TypeSyntax.Read(written, symbol =>
        {
            if (PlainType(symbol, env) is { } plain)
            {
                names.Add((symbol, plain));
                return plain;
            }

            keeps = false;
            return TypeNamedBy(symbol, env);
        }, name =>
        {
            keeps = false;
            return ConstraintNamedBy(name, env);
        });
        var read = new CachedType(type, keeps ? [.. names] : null);
        _typesRead.AddOrUpdate(written, read);
        return read;
    }

    private static bool StillMean((Symbol Name, TypeExpr Meant)[] names, Environment env)
    {
        foreach (var (name, meant) in names)
            if (!ReferenceEquals(PlainType(name, env), meant))
                return false;
        return true;
    }

    // Each built-in type, made once, with the name of the test that would give its name another meaning.
    private static readonly FrozenDictionary<string, (TypeExpr Type, string Test)> PlainTypes = BuiltInType.All.Keys
        .ToFrozenDictionary(name => name, name => ((TypeExpr)new NamedType(name), name + "?"), StringComparer.Ordinal);

    // What the program may have a type's name mean, each of which comes before a built-in type or one of .NET's.
    private readonly record struct ProgramMeanings(SExprBase? Value, SExprBase? Test, TypeDef? Declaration, string Expanded);

    private static ProgramMeanings MeaningsOf(Symbol written, Environment env, string testName)
    {
        var name = written.Name;
        var (first, then) = ScopesOf(written, env);
        if (!first.TryLookup(name, out var value)) then?.TryLookup(name, out value);
        if (!first.TryLookup(testName, out var test)) then?.TryLookup(testName, out test);
        return new(value, test, first.LookupDeclaration(name) ?? then?.LookupDeclaration(name), ExpandTypeName(written, env));
    }

    // A built-in type's name that nothing in scope gives another meaning, found without allocating.
    private static TypeExpr? PlainType(Symbol written, Environment env)
    {
        if (!PlainTypes.TryGetValue(written.Name, out var plain)) return null;
        var meant = MeaningsOf(written, env, plain.Test);
        return meant.Value is TypeAliasValue or ProtocolValue || meant.Test is not null || meant.Declaration is not null
               || meant.Expanded != written.Name
            ? null
            : plain.Type;
    }

    // What a name means as a type where it is written. The program's own declarations and imports come first, then the
    // built-in types, then .NET's.
    private TypeExpr TypeNamedBy(Symbol written, Environment env) =>
        PlainType(written, env) ?? TypeInScope(written, env);

    private TypeExpr TypeInScope(Symbol written, Environment env)
    {
        var name = written.Name;
        if (name.StartsWith("lispish/", StringComparison.Ordinal))
        {
            var own = TypeSyntax.Canonical(name["lispish/".Length..]);
            return BuiltInType.All.ContainsKey(own) ? new NamedType(own) : throw UnknownType(written);
        }

        var meant = MeaningsOf(written, env, name + "?");
        if (meant.Value is { } defined && ServerOf(defined) is { } server) return new ServerType(server);
        if (meant.Value is TypeAliasValue alias && (!IsPrivateShape(name) || MayName(name, alias, ScopesOf(written, env).Item1)))
            return alias.Type;
        if (meant.Value is ProtocolValue protocol) return ProtocolType(name, protocol.Name, () => protocol);

        if (meant.Test is { } test)
        {
            var bare = name[(name.LastIndexOf('/') + 1)..];
            var space = test switch
            {
                BuiltinFunction { Tests: { } own } => own.Space,
                ClosureValue closure => closure.Environment.ModuleName,
                _ => null
            } ?? "";
            TypeExpr Generic(TypeExpr declared) => _genericUnions.TryGetValue((space, bare), out var variables)
                ? new GenericType(name, variables, declared)
                : declared;
            if (test is BuiltinFunction { Tests: { } record })
                return Generic(Declaring(new RunRecord(name, record), record.Use));
            if (_unionTypes.ContainsKey(bare))
                return Generic(Declaring(new DeclaredUnion(name, test),
                    _sums.TryGetValue((space, bare), out var found) ? new(found, []) : null));
        }

        // A union's name that require has given, without the test that goes with it.
        var declaration = meant.Declaration;
        if (declaration is { Kind: TypeDefKind.Sum })
        {
            var union = new DeclaredUnion(name, CaseTest(declaration.Module, declaration.Name))
                .Declaring(new(declaration, []));
            return declaration.Parameters.Count == 0 ? union : new GenericType(name, declaration.Parameters, union);
        }

        var expanded = meant.Expanded;
        var (first, then) = ScopesOf(written, env);
        // A record's name that require has given, without its test.
        if (expanded == name && (first.TryLookupType(name, out var linked) || then?.TryLookupType(name, out linked) == true)
            && linked.Scope is not null && !BuiltInType.All.ContainsKey(name))
            return Declaring(new RunRecord(name, linked), linked.Use);
        // A union of .NET types is a type of .NET's, and a choice besides.
        var choice = declaration is { Kind: TypeDefKind.Choice } ? new TypeDefUse(declaration, []) : null;
        // A defenum's .NET type has a number in its name, which is not shown.
        if (expanded != name)
            return DotNet.TryFindType(expanded, out var made) && DotNet.IsDefinedEnum(made)
                ? new NamedType(expanded).Named(name)
                : Declaring(new NamedType(expanded), choice);
        var canonical = TypeSyntax.Canonical(name);
        if (BuiltInType.All.ContainsKey(canonical)) return new NamedType(canonical);
        if (canonical == "Task") return new NamedType(TypeNames.Task);
        if (DotNet.TryFindType(name, out _) || TypeNames.TrySplitGeneric(name, out var open, out _) && DotNet.TryFindType(open, out _))
            return new NamedType(name);
        throw UnknownType(written);
    }

    private static TypeExpr Declaring(TypeExpr type, TypeDefUse? use) => use is null ? type : type.Declaring(use);

    private static EvalException UnknownType(Symbol written) => new($"unknown type {written.Name}", written.Position)
    {
        Explain = _ =>
        {
            var near = Suggest.Similar(written.Name, BuiltInType.All.Keys).ToList();
            return new Diagnostic("Unknown type")
            {
                Primary = new Label(default, "no type has this name"),
                Hint = Suggest.DidYouMean(near)
                    ?? "Write a built-in type such as String or Integer, the name of a record, or a .NET type in full.",
                Fixes = written.Position.IsKnown ? FixEdits.Renames(written.Position, written.Name, near) : []
            };
        }
    };

    internal DeclaredParameter ReadDefined(Symbol name, SExprBase type, Environment env) =>
        ReadDeclared(name.Name, type, name, env, running: true);

    // Without running, what a name means is what the caller says of it, or else it is kept as written.
    private DeclaredParameter ReadDeclared(string name, SExprBase type, SExprBase whole, Environment env, bool running,
        Func<Symbol, TypeExpr>? named = null, Dictionary<string, TypeExpr>? variables = null,
        Func<string, Constraint?>? constraints = null)
    {
        Func<Symbol, TypeExpr>? meaning = running ? symbol => TypeNamedBy(symbol, env) : named;
        if (variables is not null)
        {
            var others = meaning ?? (symbol => new NamedType(TypeSyntax.Canonical(symbol.Name)));
            meaning = symbol => variables.GetValueOrDefault(symbol.Name) ?? others(symbol);
        }

        // Where a constraint is not one that is known, or cannot be applied, the rest of the type still holds.
        var read = running ? TypeSyntax.Read(type, meaning, keyword => ConstraintNamedBy(keyword, env))
            : constraints is null ? TypeSyntax.Read(type, meaning)
            : TypeSyntax.Read(type, meaning, constraints, _ => { });
        return Declare(name, type, read, whole);
    }

    private static DeclaredParameter Declare(string name, SExprBase written, TypeExpr type, SExprBase whole)
    {
        MatchArg.RequireResult(written, isResult: name == TheResult);
        return new(name, type,
            type is not MatchType && Unify.HasVariables(type) ? Unify.Show(type) : TypeSyntax.Written(written, type),
            written.Position.IsKnown ? written.Position : whole.Position);
    }

    // With the ways in that are written after its type.
    // env is null where the program is only read, which leaves a filter function and a type's other names alone.
    private DeclaredParameter Admitting(DeclaredParameter declared, SExprBase? annotated, Environment? env)
    {
        if (annotated is null || Admission.Of(annotated) is not { } admission) return declared;
        admission.RequirePassable(declared.Type, annotated);
        if (env is not null)
        {
            var rejected = admission.Rejects.Select(name => ReadType(name, env)).ToList();
            foreach (var (type, name) in rejected.Zip(admission.Rejects)) Admission.RequireArgumentType(type, name);
            admission = admission with
            {
                Rejected = rejected,
                Accepts =
                [
                    .. admission.Accepts.Select(a => a.Converter is { } converter
                        ? a with { Type = ReadType(a.Written, env), Function = ConverterFunction(declared.Name, converter, env) }
                        : Explicitly(declared, a with { Type = ReadType(a.Written, env) }))
                ],
                Function = admission.Written is { } written ? FilterFunction(declared.Name, written, env) : null
            };
        }
        return declared with { Admission = admission };
    }

    // For what has no arguments to let in.
    internal static void RefuseAdmission(SExprBase annotated, string where)
    {
        if (annotated is List list && list.FirstOrDefault(Admission.IsOption) is KeywordValue option)
            throw Admission.Bad($":{option.Name} is written only on a parameter or a record field, not on {where}", option,
                "this cannot be used here", "Remove it.");
    }

    // The declared types of a macro's parameters, in step with them.
    internal ParameterTypes DeclaredTypes(List parameters, SExprBase?[] written, List annotated, Environment env, bool running)
    {
        var originals = annotated.ToArray();
        var each = parameters.Select((parameter, i) => written[i] is { } type
            ? Admitting(ReadDeclared(parameter.ToSyntax(), type, parameter, env, running), originals[i], running ? env : null)
            : null);
        return new ParameterTypes([.. each], env);
    }

    // The :returns at the start of a macro's body, which is left without it.
    internal DeclaredParameter? DeclaredResult(ref List body, Environment env, bool running) =>
        TakeReturns(ref body) is { } type ? ReadDeclared(TheResult, type, type, env, running) : null;

    // For recur, which gives the rest parameter the sequence itself: its type is that of each item.
    private static ParameterTypes RestAsSequence(ParameterTypes types, int rest) =>
        types.Each[rest] is not { } declared ? types : types.Recurring ??= types with
        {
            Each = types.Each.SetItem(rest, declared with
            {
                Admission = null,
                Type = new UnionType(new NamedType("Seq", declared.Type), TypeExpr.Nil), Written = $"(Seq {declared.Written})"
            })
        };

    // A default of nil, or none, means that nil is taken too.
    private static DeclaredParameter Nullable(DeclaredParameter declared) =>
        Admit.Accepts(NilValue.Instance, declared.Type, static (_, _) => false)
            ? declared
            : declared with { Type = new UnionType(declared.Type, TypeExpr.Nil) };

    private bool Fits(SExprBase value, TypeExpr type, Environment scope, SourcePosition at) =>
        RunsNoTest(value, type) ? Admit.Accepts(value, type) : FitsWithTests(value, type, scope, at);

    // Apart, as what runs a test is allocated on entry to the method that makes it, whether or not a test is run.
    private bool FitsWithTests(SExprBase value, TypeExpr type, Environment scope, SourcePosition at) =>
        Admit.Accepts(value, type, Asks(scope, at));

    // Whether the answer takes no test that the program wrote, nor a walk into the value that might come to one.
    private static bool RunsNoTest(SExprBase value, TypeExpr type) => type switch
    {
        RunRecord declared => declared.Arguments.Count == 0,
        // Anything that can be called fits.
        FunctionType => true,
        TestedType declared => Admit.IsOfOwnUnion(value, declared) && IsMarked(value, declared.Arguments),
        _ when TypeArguments.SumOf(type) is { } use => TypeArguments.IsOf(value, use) && IsMarked(value, use.Arguments),
        // The columns of a frame may be given by a record, whose fields have tests that it does not show here.
        NamedType { Name: "Frame" } named => named.Arguments.Count == 0,
        NamedType named => NoneHasTest(named.Arguments),
        UnionType union => NoneRunsTest(value, union.Choices),
        IntersectionType all => NoneRunsTest(value, all.All),
        BoundedType bounded => AllBuiltIn(bounded.Bounds) && RunsNoTest(value, bounded.Type),
        ShapeType shape => NoneHasTest(shape),
        TupleType tuple => NoneHasTest(tuple.Items),
        ValuesType => true,
        _ => false
    };

    // Of what a value holds, whatever that is: no value is known here, so a union's own test counts as one.
    private static bool NoneHasTest(IReadOnlyList<TypeExpr> types)
    {
        for (var i = 0; i < types.Count; i++)
            if (!RunsNoTest(NilValue.Instance, types[i]))
                return false;
        return true;
    }

    private static bool NoneHasTest(ShapeType shape)
    {
        for (var i = 0; i < shape.Entries.Count; i++)
            if (!RunsNoTest(NilValue.Instance, shape.Entries[i].Type))
                return false;
        return true;
    }

    private static bool AllBuiltIn(IReadOnlyList<Bound> bounds)
    {
        for (var i = 0; i < bounds.Count; i++)
            if (bounds[i].Test is not null)
                return false;
        return true;
    }

    private static bool NoneRunsTest(SExprBase value, IReadOnlyList<TypeExpr> choices)
    {
        for (var i = 0; i < choices.Count; i++)
            if (!RunsNoTest(value, choices[i]))
                return false;
        return true;
    }

    private static bool IsMarked(SExprBase value, IReadOnlyList<TypeExpr> arguments) => arguments.Count == 0
        || value is RecordValue { CheckedFor: { } marked } && TypeArguments.Covers(marked, arguments);

    // Keywords, written for a value of an enum, are made that value where one is asked for.
    private static SExprBase Converted(SExprBase value, TypeExpr type)
    {
        value = Sizes.Apply(value, type);
        if (value is not (KeywordValue or SetValue)) return value;
        return TypeSubstitution.WithoutNil(type) is UnionType union ? ToChoice(value, union) : ToEnum(value, type) ?? value;
    }

    // Apart, so that a value that is no keyword allocates nothing for what reads it.
    private static SExprBase ToChoice(SExprBase value, UnionType union)
    {
        // A choice that takes the keyword as it is keeps it one.
        if (union.Choices.Any(c => EnumOf(c) is null && Admit.Accepts(value, c))) return value;
        return union.Choices.Select(c => ToEnum(value, c)).FirstOrDefault(made => made is not null) ?? value;
    }

    private static SExprBase? ToEnum(SExprBase value, TypeExpr type) =>
        EnumOf(type) is { } found && DotNet.TryConvert(value, found, out var converted)
            ? new DotNetObject(converted.Value!)
            : null;

    // None of the built-in names is an enum, and looking for a .NET type by one of them is slow.
    internal static Type? EnumOf(TypeExpr type) =>
        TypeSubstitution.WithoutNil(type) is NamedType { Name: var name } && !BuiltInType.All.ContainsKey(name)
        && DotNet.TryFindType(name, out var found) && found.IsEnum
            ? found
            : null;

    // Whether a value fits, and what is bound for it.
    private bool TryAdmit(string name, DeclaredParameter declared, SExprBase value, Environment scope, SourcePosition at,
        out SExprBase bound, bool fitted = false) =>
        TryAdmit(name, declared, value, scope, at, out bound, converts: false, out _, fitted);

    // tried is what converting came to, so that an error does not run a conversion again.
    private bool TryAdmit(string name, DeclaredParameter declared, SExprBase value, Environment scope, SourcePosition at,
        out SExprBase bound, bool converts, out ImplicitConversion.Outcome? tried, bool fitted = false,
        ClaimPlan? plan = null, SourcePosition written = default)
    {
        tried = null;
        _justRefused = null;
        var fits = fitted || Arrives(declared, ref value, scope, at, converts, out tried);

        // A type that a matches? or a pattern found only asked, so it claims nothing.
        if (fits && plan is not null && declared.FoundBy is null && HoldsCell(declared.Type) && !Settled(value, declared.Type))
        {
            Rehearse(plan, name, value, declared, scope, at, written);
            plan.Deferred.Add((value, declared, scope));
        }
        else if (fits && declared.FoundBy is null && HoldsCell(declared.Type))
        {
            // Looked at whole first, so that a value that is refused is left with no container typed.
            Rehearse(new ClaimPlan(), name, value, declared, scope, at, written);
            fits = Claim(value, declared.Type, declared, scope, at);
        }
        bound = fits ? Checking(name, declared, Converted(value, declared.Type), scope, at) : value;
        // A type that a matches? or a pattern found only asked, so it holds a function to nothing.
        if (fits && declared.FoundBy is null) bound = HoldAll(name, declared, bound, scope);
        return fits;
    }

    // A write to something that keeps a type, which is admitted as an argument of a parameter is (ADR 0013).
    private bool TryWrite(string name, TypeExpr type, SExprBase value, Environment scope, SourcePosition at,
        out SExprBase held) =>
        TryAdmit(name, new DeclaredParameter("item", type, type.ToString(), default), value, scope, at, out held);

    // The arguments that are given by their place, as they are to be bound, which is a copy where any is converted. Named
    // ones are checked as they are matched to their names.
    private SExprBase[] CheckArguments(ClosureValue closure, ParameterTypes types, SExprBase[] args, List? call, SourcePosition at,
        ClaimPlan? plan = null)
    {
        var bound = args;
        var positional = closure.Required + closure.OptionalCount;
        var rest = closure.IsVariadic ? positional : -1;
        var fitted = FitFirst(closure, null, types.Each, positional, rest, args, types.Scope, call, at, plan);

        for (var i = 0; i < args.Length; i++)
        {
            if (TypeAt(types.Each, i, positional, rest) is not { } declared) continue;
            var converted = AdmitArgument(CalledName(closure, call), declared, args, i, types.Scope, call, at, fitted, plan);
            if (ReferenceEquals(converted, args[i])) continue;
            if (ReferenceEquals(bound, args)) bound = [.. args];
            bound[i] = converted;
        }

        return bound;
    }

    // Whether a value fits what is declared, as it is or once converted, and then the converted value takes its place.
    // tried is what converting came to, and converted values are offered only where converts says so.
    private bool Arrives(DeclaredParameter declared, ref SExprBase value, Environment scope, SourcePosition at,
        bool converts, out ImplicitConversion.Outcome? tried)
    {
        tried = null;
        var fits = Fits(value, declared.Type, scope, at);
        if (!converts) return fits;
        var accepted = declared.Admission?.Accepting(value);
        var refused = declared.Admission is { } admission
            ? Refusal(admission, declared.Name, value, declared.Type, fits, at)
            : null;
        // What :accepts lists gets past a filter, as the parameter asked for it by name.
        if (accepted is not null)
        {
            if (fits && refused is null) return true;
            value = Accepted(declared.Name, accepted, declared.Type, value, at);
            tried = new ImplicitConversion.Made(value);
        }
        else if (refused is not null)
        {
            tried = refused;
            return false;
        }
        else if (fits)
        {
            // Only a value that does not fit is looked at for a conversion, so that one that does costs nothing more.
            return true;
        }
        else if ((tried = ImplicitConversion.Of(value, declared.Type, _conversions)) is ImplicitConversion.Made made)
        {
            value = made.Value;
        }
        else if (tried is ImplicitConversion.Own own)
        {
            value = Convert(own.Conversion, value, at);
            tried = new ImplicitConversion.Made(value);
        }
        else
        {
            return false;
        }

        _justRefused = null;
        return Fits(value, declared.Type, scope, at);
    }

    // The type of the argument in a place, where those past positional have the type of the one at rest, if there is one.
    private static DeclaredParameter? TypeAt(ImmutableArray<DeclaredParameter?> each, int i, int positional, int rest) =>
        i < positional ? each[i] : rest >= 0 ? each[rest] : null;

    // Where a container would be given its type, every argument is looked at first, so that a refused call claims none of
    // them. False where none would be, and then nothing has been looked at. The function is closure's, or else name.
    private bool FitFirst(ClosureValue? closure, string? name, ImmutableArray<DeclaredParameter?> each, int positional,
        int rest, SExprBase[] args, Environment scope, List? call, SourcePosition at, ClaimPlan? plan = null)
    {
        var holds = false;
        for (var i = 0; i < args.Length && !holds; i++)
            holds = TypeAt(each, i, positional, rest) is { } first && HoldsCell(first.Type) && !Settled(args[i], first.Type);
        if (!holds) return false;
        plan ??= new ClaimPlan();
        for (var i = 0; i < args.Length; i++)
        {
            _justRefused = null;
            if (TypeAt(each, i, positional, rest) is not { } asked) continue;
            var arrived = args[i];
            if (Arrives(asked, ref arrived, scope, at, converts: true, out var tried))
                Rehearse(plan, name ?? CalledName(closure!, call), arrived, asked, scope, at, WrittenAt(call, args.Length, i));
            else
            {
                var called = name ?? CalledName(closure!, call);
                throw Unconverted(called, asked.Name, asked, args[i], tried, ExpressionAt(call, args.Length, i), at)
                      ?? WrongArgument(called, asked, AsChecked(args[i], tried), scope,
                          ExpressionAt(call, args.Length, i), at);
            }

            args[i] = arrived;
        }

        return true;
    }

    // The argument as it is to be bound, once it has been found to be what is declared.
    private SExprBase AdmitArgument(string name, DeclaredParameter declared, SExprBase[] args, int index, Environment scope,
        List? call, SourcePosition at, bool fitted = false, ClaimPlan? plan = null)
    {
        if (!TryAdmit(name, declared, args[index], scope, at, out var converted, converts: true, out var tried, fitted, plan))
            throw Unconverted(name, declared.Name, declared, args[index], tried, ExpressionAt(call, args.Length, index), at)
                ?? WrongArgument(name, declared, AsChecked(args[index], tried), scope,
                    ExpressionAt(call, args.Length, index), at);
        NotePassed(converted, args[index], WrittenAt(call, args.Length, index));
        if (Mismatch.HasShape(declared.Type) && UnknownKey(name, declared, ExpressionAt(call, args.Length, index), at) is { } unknown)
            throw unknown;
        return converted;
    }

    // The function that has just been held to a type remembers where it was passed in.
    private static void NotePassed(SExprBase bound, SExprBase given, SourcePosition written)
    {
        if (!ReferenceEquals(bound, given) && HeldOf(bound) is { } held) held.Written = written;
    }

    // The argument as it was written, if the call has the arguments as they were written, as one through apply need not.
    private static SExprBase? ExpressionAt(List? call, int count, int index) =>
        call is not null && call.Count == count + 1 ? call[index + 1] : null;

    private static SourcePosition WrittenAt(List? call, int count, int index) =>
        ExpressionAt(call, count, index)?.Position ?? default;

    private EvalException WrongArgument(string name, DeclaredParameter declared, SExprBase given, Environment scope,
        SExprBase? written, SourcePosition at) =>
        // A missing key is most likely the unknown one, misspelled, so that is said first.
        UnknownKey(name, declared, written, at)
        ?? WrongInside(name, declared.Name, declared, given, scope, written, at)
        ?? WrongType(name, declared, given, written?.Position ?? default, at);

    private EvalException WrongType(
        string name, DeclaredParameter declared, SExprBase given, SourcePosition written, SourcePosition at)
    {
        if (ChoicesOf(declared.Type) is { } choices)
            return WrongChoice(name, declared, choices, given, written, at);

        var (shown, kind, expected, must) = Said(declared, given, out var bound);
        var because = declared.Type.Spelling.Because is { } why ? $". {why}" : "";
        // Only what is read and not run has a result judged as a value that was given.
        if (declared.Name == TheResult)
            return WrongWrittenResult(name, declared, given, (shown, kind, expected, must), written.IsKnown ? written : at,
                ConvertingNumber(declared.Type, given, written));
        return new EvalException($"{name}: {declared.Name} {must}, but was given {shown}, {kind}{because}",
            written.IsKnown ? written : at)
        {
            Explain = _ => new Diagnostic(TitleFor(declared.Type, given))
            {
                Fixes = ConvertingNumber(declared.Type, given, written)?.Fixes ?? [],
                Primary = new Label(default, written.IsKnown ? $"this is {kind}" : $"{name} is given {shown}, {kind}"),
                Headline = bound is not null ? $"{Headlines.Named(declared.Name)} {bound}"
                    : MustBe(declared.Name, declared.Type, given, kind),
                CardHint = Fitting(declared, given),
                Text = declared.Type.Spelling.Because is { } reason ? $"{reason}." : null,
                Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{declared.Name} is declared here")] : [],
                ExpectedIntro = $"{name} expects {declared.Name} to be:",
                Expected = WithDefinition(declared.Type, expected),
                ActualIntro = "But it was given:",
                Actual = shown,
                Hint = ConvertingNumber(declared.Type, given, written)?.Hint ?? Advice(declared, given)
            }
        };
    }

    private static EvalException WrongWrittenResult(string name, DeclaredParameter returns, SExprBase given,
        (string Shown, string Kind, string Expected, string Must) said, SourcePosition at,
        (string Hint, IReadOnlyList<Fix> Fixes)? converting) =>
        new($"{name}: the result {said.Must}, but is {said.Shown}, {said.Kind}"
            + (returns.Type.Spelling.Because is { } because ? $". {because}" : ""), at)
        {
            Explain = _ => new Diagnostic("Wrong result")
            {
                Headline = MustReturn(name, returns.Type, given, said.Kind),
                Primary = new Label(default, $"this is {said.Kind}"),
                Text = returns.Type.Spelling.Because is { } reason ? $"{reason}, so the result is {returns.Type}." : null,
                Secondary = returns.At.IsKnown ? [new Label(returns.At, "the result is declared here")] : [],
                ExpectedIntro = $"{name} declares that it returns:",
                Expected = WithDefinition(returns.Type, said.Expected),
                ActualIntro = "But this gives:",
                Actual = said.Shown,
                Hint = converting?.Hint ?? $"Make {name} give a value that fits, or change its :returns.",
                Fixes = converting?.Fixes ?? []
            }
        };

    // What was given, what it is, and what was asked for, with names in full where the short ones read alike.
    private static (string Shown, string Kind, string Expected, string Must) Said(DeclaredParameter declared, SExprBase given) =>
        Said(declared, given, out _);

    // bound is what a broken constraint says a value must do, for an editor's headline.
    private static (string Shown, string Kind, string Expected, string Must) Said(
        DeclaredParameter declared, SExprBase given, out string? bound)
    {
        var shown = Blame.ShownWithin(given, 60);
        var kind = Blame.Describe(given);
        var expected = Description(declared.Type) ?? declared.Written;
        var actual = Blame.TypeName(given);
        if (given is PidValue pid
            && TypeSubstitution.WithoutNil(declared.Type) is NamedType { Name: "Pid", Arguments: [ServerType { Definition: var asked }] })
        {
            kind = pid.Server is not { } runs ? "a pid of no server"
                : runs.Name == asked.Name ? $"a pid of an earlier defserver {runs.Name}"
                : $"a (Pid {runs.Name})";
        }
        else if (given is RecordValue made && TypeSubstitution.WithoutNil(declared.Type) is RunRecord { Record: var own }
            && own != made.Type && own.Name == made.Type.Name)
        {
            static string Qualified(RecordType type) => type.Space is { } space ? $"{space}/{type.Name}" : type.Name;
            (kind, expected) = own.Space == made.Type.Space
                ? ($"{Inference.Article(actual)} of an earlier defrecord", expected)
                : (Inference.Article(Qualified(made.Type)), Qualified(own));
        }
        else if (DotNetDictionary(given, declared.Type) is { } dotNet)
        {
            (shown, kind) = ($"#<{dotNet}>", $"a .NET {dotNet}");
        }
        else if (KeptFor(given, declared.Type) is var (container, kept))
        {
            kind = $"{(container == "Atom" ? "an" : "a")} ({container} {kept.Type})";
        }
        else if (given is LazySeq && AsksForList(declared.Type))
        {
            if (shown == "(...)") shown = "a lazy sequence, with no items made yet";
        }
        else if (given is VectorTail or ConsSequence && AsksForList(declared.Type))
        {
            kind = "a sequence, but not a List";
        }
        else if (actual == expected.Split('.')[^1])
        {
            var full = given switch
            {
                DotNetObject { Value: { } value } => value.GetType().FullName,
                _ => "lispish/" + actual
            };
            kind = $"a {full}";
            if (declared.Type is NamedType named && !expected.Contains('.'))
                expected = (BuiltInType.All.ContainsKey(named.Name) ? "lispish/" : "") + named.Name;
        }

        return Complaint(declared.Type, given, out bound) is { } complaint
            ? (shown, kind, $"{expected}, which {complaint}", complaint)
            : (shown, kind, expected, $"must be {expected}");
    }

    private static string SeqInPlaceOf(TypeExpr declared, NamedType list)
    {
        var seq = list.Arguments is [var item] ? $"(Seq {item})" : "Seq";
        return Admit.Accepts(NilValue.Instance, declared) ? $"(or {seq} nil)" : seq;
    }

    // Null where Said has more to say of what was given than a headline would hold.
    private static string? MustBe(string subject, TypeExpr type, SExprBase given, string kind) =>
        ToldApart(kind, given, type) ? null : Headlines.MustBe(subject, type, Description(type), given);

    private static string? MustReturn(string function, TypeExpr type, SExprBase given, string kind) =>
        ToldApart(kind, given, type) ? null : Headlines.MustReturn(function, type, Description(type), given);

    // Whether Said has more to say of what was given than its type, which a short headline would leave out.
    private static bool ToldApart(string kind, SExprBase given, TypeExpr type) =>
        kind != Blame.Describe(given) || given is LazySeq && AsksForList(type);

    private static bool AsksForList(TypeExpr type) =>
        TypeSubstitution.WithoutNil(type) is NamedType { Name: "List" };

    // The type that a container keeps, where one of its kind was asked for with another.
    private static (string Container, KeptType Kept)? KeptFor(SExprBase given, TypeExpr asked) =>
        TypeSubstitution.WithoutNil(asked) is not NamedType { Arguments.Count: > 0 } named ? null
        : named.Name == "Atom" && given is AtomCell { Kept: { } atom } ? ("Atom", atom)
        : named.Name == "TRef" && given is TRefCell cell && KeptOf(cell) is { } tref ? ("TRef", tref)
        : null;

    // The short name of a dictionary that new or .NET made, where a mutable dictionary is asked for.
    private static string? DotNetDictionary(SExprBase given, TypeExpr asked)
    {
        if (TypeSubstitution.WithoutNil(asked) is not NamedType { Name: DictionaryTypes.Name }
            || given is not DotNetObject { Value: System.Collections.IDictionary and not IKeptDictionary } held)
            return null;
        var type = held.Value!.GetType();
        static string Short(Type named) => TypeAliases.ShortName(DotNet.NameOf(named));
        return type.IsGenericType
            ? $"{Short(type)}<{string.Join(", ", type.GetGenericArguments().Select(Short))}>"
            : Short(type);
    }

    private static string? DictionaryAdvice(DeclaredParameter declared, SExprBase given)
    {
        if (TypeSubstitution.WithoutNil(declared.Type) is not NamedType { Name: DictionaryTypes.Name, Arguments: [var key, var value] }
            || !DictionaryTypes.IsHeld(given, out var held))
            return null;
        if (held is not IKeptDictionary made)
            return DictionaryTypes.Matches(held, key, value)
                ? null
                : "A dictionary that new or .NET made has the types that .NET gave it. "
                  + $"Declare {declared.Name} with those, or make the dictionary with mutable-dict.";
        if (made.Keeps is not { } keeps
            || !(keeps.Key is { } keys && KeptType.Asks(key) && !keys.Is(key)
                 || keeps.Value is { } values && KeptType.Asks(value) && !values.Is(value)))
            return null;
        var kept = $"({DictionaryTypes.Name} {keeps.Key?.Type ?? TypeExpr.Any} {keeps.Value?.Type ?? TypeExpr.Any})";
        return "A dictionary keeps the types it was first declared with. "
               + $"Declare {declared.Name} as {kept}, or pass another dictionary.";
    }

    // A value of the right type that a constraint or a test refuses is not one of the wrong type.
    private static string TitleFor(TypeExpr type, SExprBase given) =>
        RefusedByRule(type, given) ? "Value not allowed" : "Wrong type";

    private static bool RefusedByRule(TypeExpr type, SExprBase given) => type switch
    {
        BoundedType bounded => Admit.Accepts(given, bounded.Type),
        WhereType where => Admit.Accepts(given, where.Type),
        UnionType union => union.Choices.Any(c => RefusedByRule(c, given)),
        _ => false
    };

    // What would fit, where a value is past a least or a most.
    private static string? Fitting(DeclaredParameter declared, SExprBase given)
    {
        if (TypeSubstitution.WithoutNil(declared.Type) is not BoundedType bounded || !Admit.Accepts(given, bounded.Type)
            || BrokenBound(bounded, given) is not { Constraint: { IsBuiltIn: true } broken, Values: [var limit] })
            return null;
        var way = broken.Must switch { "must be at least" => "more", "must be at most" => "less", _ => null };
        return way is null ? null : $"Pass {limit.ToSyntax()} or {way}, or change the type of `{declared.Name}`.";
    }

    // What the :error of a program's own constraint says, where that is what refuses the value.
    private static string? Complaint(TypeExpr type, SExprBase given, out string? bound)
    {
        bound = null;
        if (TypeSubstitution.WithoutNil(type) is not BoundedType bounded || !Admit.Accepts(given, bounded.Type)) return null;
        var reading = EditorLimits.IsReading;
        var broken = BrokenBound(bounded, given);
        if (broken?.Constraint is not { } refused) return null;
        if (refused.Must is { } must && broken.Values is [var limit]) bound = $"{must} {limit.ToSyntax()}";
        var said = reading && !refused.IsBuiltIn
            ? refused.ProvenSays?.Invoke(given, broken.Values)
            : refused.Says?.Invoke(given, broken.Values);
        if (said is null) return null;
        bound = ReferenceEquals(bounded, type) ? said : said + ", or be nil";
        return bound;
    }

    // The first that refuses, as a later check may rely on an earlier one.
    private static Bound? BrokenBound(BoundedType bounded, SExprBase given)
    {
        // What an editor says of a value runs only what has been proven pure.
        var reading = EditorLimits.IsReading;
        return bounded.Bounds.FirstOrDefault(b => !(b.Constraint is { } held
            && (held.Native ?? (reading ? held.Proven : held.Run)) is { } holds
                ? !(b.Test is { } test && Refused(test, given)) && holds(given, b.Values)
                : true));
    }

    // What a where test says it is, in place of how it is written.
    private static string? Description(TypeExpr type) => type switch
    {
        WhereType where => where.Description,
        DeclaredProtocol { Protocol: var protocol } => $"a value that satisfies {protocol}",
        UnionType { Choices: [WhereType where, var other] } when other.Equals(TypeExpr.Nil) => $"{where.Description}, or nil",
        _ => null
    };

    // A name that deftype gave says nothing of what fits, so the type it was given to follows it.
    private static string WithDefinition(TypeExpr type, string expected) =>
        type.Spelling.Alias == expected && type.WorkedOut != expected
        && !expected.StartsWith('(')
            ? $"{expected}, which is {type.WorkedOut}"
            : expected;

    private static string Advice(DeclaredParameter declared, SExprBase given) =>
        declared.BuiltIn
        ? BuiltInAdvice(declared)
        : DictionaryAdvice(declared, given) is { } dictionary
        ? dictionary
        : KeptFor(given, declared.Type) is var (container, kept)
        ? $"{(container == "Atom" ? "An atom" : "A tref")} keeps the type it was first declared with. Declare {declared.Name} as ({container} {kept.Type}), or pass another {(container == "Atom" ? "atom" : "tref")}."
        : given is LazySeq or VectorTail or ConsSequence
        && TypeSubstitution.WithoutNil(declared.Type) is NamedType { Name: "List" } list
        ? $"Declare {declared.Name} as {SeqInPlaceOf(declared.Type, list)}, which takes any sequence."
        : declared.Type is DeclaredProtocol { Protocol: var protocol } && given is not NilValue
        ? ExtendedName(given) is { } type && (protocol != "seq" || given is RecordValue)
            ? $"Pass a value that satisfies {protocol}, or give its type the methods with (extend {type} {protocol} ...)."
            : $"Pass a value that satisfies {protocol}."
        : ConvertingNumber(declared.Type, given, default) is { } converting
        ? converting.Hint
        : given is NilValue && !Unify.HasVariables(declared.Type)
        ? $"To let {declared.Name} be nil, declare it as (or {declared.Written} nil)."
        : $"Give {declared.Name} a value that fits, or change its declared type.";

    private static string BuiltInAdvice(DeclaredParameter declared) => $"Pass a value of type {declared.Written} in its place.";

    // What extend calls the type of a value, or null where it has no name for it.
    private static string? ExtendedName(SExprBase given) =>
        given is RecordValue record ? record.Type.Name : BuiltinType.Of(given) is BuiltinType built ? built.Name : null;

    private EvalException WrongDefault(string name, DeclaredParameter declared, SExprBase value, SourcePosition written)
    {
        var (shown, kind, expected, must) = Said(declared, value);
        return new EvalException($"{name}: the default of {declared.Name} {must}, but is {shown}, {kind}", written)
        {
            Explain = _ => new Diagnostic("Wrong default")
            {
                Headline = $"The default of `{declared.Name}` must be "
                    + (Description(declared.Type) ?? Headlines.Wanted(declared.Type)),
                Primary = new Label(default, $"this default is {kind}"),
                Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{declared.Name} is declared here")] : [],
                Hint = $"Write a default that is {expected}, or change the type."
            }
        };
    }

    internal const string TheResult = "the result";

    // What a function or macro gave, as it is to be passed on; a result that its :returns refuses is an error.
    private SExprBase CheckResult(string name, DeclaredParameter returns, SExprBase value, Environment scope, SourcePosition at) =>
        TryAdmit(name, returns, value, scope, at, out var bound, converts: true, out var tried)
            ? bound
            : throw (Unconverted(name, TheResult, returns, value, tried, null, at)
                ?? WrongInside(name, TheResult, returns, AsChecked(value, tried), scope, null, at)
                ?? WrongResult(name, returns, AsChecked(value, tried), at));

    // The declared result of one call, which the value of an argument may pick.
    private static DeclaredParameter ResultFor(ClosureValue closure, Environment call) =>
        closure.Returns!.Type.Spelling.Match is { } match && call.TryLookup(match.Parameter, out var given)
            && match.For(closure.Returns.Type, given) is var chosen && !ReferenceEquals(chosen, closure.Returns.Type)
            ? closure.Returns with { Type = chosen, Written = chosen.ToString() }
            : closure.Returns!;

    // A result that is still to be checked, where a call in tail position has taken the place of its caller. Chained,
    // the latest first, as most calls have only the one.
    private sealed class Pending(string name, DeclaredParameter returns, Environment scope, SourcePosition at)
    {
        public string Name => name;
        public DeclaredParameter Returns => returns;
        public Environment Scope => scope;
        public SourcePosition At => at;

        // The fn type whose result this is, if it is not a declared :returns.
        public Contract? Held { get; init; }

        public Pending? Earlier { get; set; }
    }

    // What an async function's results are still to be checked against, which its tail calls add to as it awaits.
    private sealed class Promised
    {
        public Pending? Latest;
    }

    private SExprBase CheckResults(Pending pending, SExprBase value)
    {
        for (var next = pending; next is not null; next = next.Earlier)
            value = next.Held is { } held
                ? CheckHeldValue(held, next.Returns, value, next.At)
                : CheckResult(next.Name, next.Returns, value, next.Scope, next.At);
        return value;
    }

    // Once for each declaration, so that tail calls that go round do not add up. A where test may read what a closure
    // holds, so each closure's is asked.
    private static void Expect(
        ref Pending? pending, string name, DeclaredParameter returns, Environment scope, SourcePosition at)
    {
        if (pending is not null)
        {
            var tested = CallSignature.IsTested(returns.Type);
            for (var other = pending; other is not null; other = other.Earlier)
                if (other.Held is null && other.Returns == returns && (!tested || ReferenceEquals(other.Scope, scope)))
                    return;
        }

        pending = new Pending(name, returns, scope, at) { Earlier = pending };
    }

    private static void Expect(ref Pending? pending, ClosureValue closure, Environment call, SourcePosition at) =>
        Expect(ref pending, closure.Name ?? "the function", ResultFor(closure, call), closure.Environment, at);

    private static EvalException WrongResult(string name, DeclaredParameter returns, SExprBase given, SourcePosition at)
    {
        var (shown, kind, expected, must) = Said(returns, given);
        var because = returns.Type.Spelling.Because is { } why ? $". {why}" : "";
        return new EvalException($"{name}: the result {must}, but is {shown}, {kind}{because}", at)
        {
            Explain = _ => new Diagnostic("Wrong result")
            {
                Headline = MustReturn(name, returns.Type, given, kind),
                Primary = new Label(default, $"this call of {name} gives {kind}"),
                Text = returns.Type.Spelling.Because is { } reason ? $"{reason}, so the result is {returns.Type}." : null,
                Secondary = returns.At.IsKnown
                    ? [new Label(returns.At, returns.Protocol is { } owner
                        ? $"the protocol {owner} declares the result here" : "the result is declared here")]
                    : [],
                ExpectedIntro = $"{name} declares that it returns:",
                Expected = WithDefinition(returns.Type, expected),
                ActualIntro = "But it gave:",
                Actual = shown,
                Hint = given is NilValue
                    ? $"To let the result be nil, declare it as (or {returns.Written} nil)."
                    : ConvertingNumber(returns.Type, given, default)?.Hint
                        ?? $"Make {name} give a value that fits, or change its :returns."
            }
        };
    }

    // A macro's :returns is of what the call of it gives, so the code that it is expanded to is wrapped in the check, where it is not in tail position.
    private List CheckedExpansion(MacroValue macro, SExprBase code, List call) =>
        List.Cons(new BuiltinFunction(macro.Name, (args, at) => CheckResult(macro.Name, macro.Returns!, args[0], macro.Environment, at)),
            new List(code), call.Position);

    // Null where the type is one that cannot be told, such as a type parameter of a generic method.
    private DeclaredParameter? ReadAssigned(string name, SExprBase type, Environment env)
    {
        try
        {
            return ReadDefined(new Symbol(name), type, env);
        }
        catch (EvalException)
        {
            return null;
        }
    }

    // (set! name value), where the name has a declared type.
    internal SExprBase CheckAssigned(Symbol name, SExprBase value, List form, Environment env)
    {
        if (env.DeclaredOf(name.Name) is not var (declared, scope)) return value;
        var written = form[2];
        if (!TryAdmit("set!", declared, value, scope, written.Position, out var bound))
            throw WrongArgument("set!", declared, value, scope, written, form.Position);
        NotePassed(bound, value, written.Position);
        return Mismatch.HasShape(declared.Type) && UnknownKey("set!", declared, written, form.Position) is { } unknown
            ? throw unknown
            : bound;
    }

    // (def (name :type T) value)
    internal SExprBase CheckDefined(DeclaredParameter declared, Symbol name, SExprBase value, SExprBase written, Environment env)
    {
        var unknown = UnknownKey("def", declared, written, written.Position);
        if (TryAdmit("def", declared, value, env, written.Position, out var bound))
        {
            NotePassed(bound, value, written.Position);
            return unknown is null ? bound : throw unknown;
        }

        throw unknown
              ?? WrongInside("def", declared.Name, declared, value, env, written, written.Position)
              ?? WrongDefinition(name, declared, value, written);
    }

    private static EvalException WrongDefinition(Symbol name, DeclaredParameter declared, SExprBase value, SExprBase written)
    {
        var (shown, kind, expected, must) = Said(declared, value);
        return new EvalException($"def: {name.Name} {must}, but was given {shown}, {kind}",
            written.Position.IsKnown ? written.Position : name.Position)
        {
            Explain = _ => new Diagnostic(TitleFor(declared.Type, value))
            {
                Headline = MustBe(name.Name, declared.Type, value, kind),
                Primary = new Label(default, $"this is {kind}"),
                Secondary = declared.At.IsKnown ? [new Label(declared.At, $"{name.Name} is declared here")] : [],
                Hint = Advice(declared, value)
            }
        };
    }
}
