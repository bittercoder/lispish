using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Reflection.Emit;

namespace Lispish;

public sealed partial class Evaluator
{
    internal static RecordShape ReadDefrecord(List form, Environment env)
    {
        var parts = WithoutMeta(WithoutRecordDoc(form).Left).Left.ToArray();
        var isStruct = parts.Length > 2 && parts[2] is KeywordValue { Name: "struct" };
        var at = isStruct ? 3 : 2;
        var members = parts.Length == at + 2 && parts[at + 1] is List { IsEmpty: false, First: KeywordValue { Name: "members" } } written_
            ? written_
            : null;
        var length = at + (members is null ? 1 : 2);
        if (parts.Length != length || BindingList.Of(parts[at], "defrecord") is not { } fieldList)
            throw BadForm("defrecord expects (defrecord name [field...])", form, env,
                parts.Length == length ? parts[at] : null, parts.Length == length ? "this is not a vector of fields" : null);
        if (form[1] is not Symbol { Package: null } name)
            throw Misshapen($"defrecord: expected a symbol to name the record, got {form[1].ToSyntax()}", form,
                form[1], "this is not a name");
        if (BuiltinType.TryFind(name.Name, out _))
            throw new EvalException($"defrecord: {name.Name} is the name of a built-in type", name.Position);
        if (GenericName.Split(name.Name) is (var bare, { Count: > 0 } variables))
            throw TakesNoTypeVariables(name, bare, variables);

        RequireBindable(name, env);

        var fields = ImmutableArray.CreateBuilder<string>(fieldList.Count);
        var types = ImmutableArray.CreateBuilder<SExprBase?>(fieldList.Count);
        foreach (var annotated in fieldList)
        {
            var written = MetaClause.Strip(annotated).Bare;
            var (field, type) = TypeSyntax.IsAnnotated(written) ? TypeSyntax.Split((List)written) : (written, null);
            if (field is not Symbol { Package: null } symbol)
                throw new EvalException(
                    $"defrecord: field names must be symbols, got {field.ToSyntax()}", field.Position);
            if (fields.Contains(symbol.Name))
                throw new EvalException($"defrecord: duplicate field: {symbol.Name}", symbol.Position);
            if (fields.FirstOrDefault(f => DotNet.MemberName(f) == DotNet.MemberName(symbol.Name)) is { } alike)
                throw RecordFaults.Of(
                    $"defrecord: the fields {alike} and {symbol.Name} are both {DotNet.MemberName(symbol.Name)} in .NET",
                    symbol.Position, $"this is {DotNet.MemberName(symbol.Name)} too",
                    "Rename one of them, so that .NET can tell them apart.");
            // Without running, what a name means is not known, so only how the type is written is checked.
            if (type is not null) TypeSyntax.Read(type);
            fields.Add(symbol.Name);
            types.Add(type);
        }

        return new(name, fields.MoveToImmutable(), types.MoveToImmutable(), isStruct, members);
    }

    // How the entries of a record's (:meta ...) are written. What their keys are is only known when it runs.
    private static void CheckRecordMetadata(List form)
    {
        var clauses = WithoutMeta(WithoutRecordDoc(form).Left).Clauses;
        foreach (var item in WrittenFields(form))
            if (MetaClause.Strip(item).Clause is { } said) clauses.Add(said);
        foreach (var clause in clauses)
        {
            var skipped = clause.Count > 1 ? clause[1] switch
            {
                KeywordValue { Name: "union" } => 3,
                KeywordValue { Name: "case" or "later" } => 2,
                _ => 1
            } : 1;
            foreach (var entry in clause.ToArray().Skip(skipped))
                foreach (var argument in MetaEntry(entry).Call.Rest)
                    RequireLiteral(argument);
        }
    }

    internal static bool IsWrittenStruct(List form)
    {
        form = WithoutMeta(WithoutRecordDoc(form).Left).Left;
        return form.Count > 2 && form[2] is KeywordValue { Name: "struct" };
    }

    // The fields of a defrecord as written, for what reads them without running it.
    internal static IEnumerable<SExprBase> WrittenFields(List form)
    {
        var at = IsWrittenStruct(form) ? 3 : 2;
        form = WithoutMeta(WithoutRecordDoc(form).Left).Left;
        return form.Count > at ? BindingList.Items(form[at]) ?? [] : [];
    }

    // A doc string follows the name, so the rest of the form is read without it.
    internal static (List Left, string? Doc) WithoutRecordDoc(List form)
    {
        if (form.Count < 4 || form[2] is not StringValue doc) return (form, null);
        var items = form.ToArray();
        return (new([.. items[..2], .. items[3..]]) { Position = form.Position }, doc.Value);
    }

    private static EvalException TakesNoTypeVariables(Symbol name, string bare, IReadOnlyList<string> variables)
    {
        var message = $"defrecord: a record takes no type variables, got {name.Name}";
        return new(message, name.Position)
        {
            Explain = _ => new Diagnostic("Type variables on a record")
            {
                Primary = new Label(default, "a record takes no type variables"),
                Text = "A union takes type variables. A union with one case, named as the union is, holds fields as a record does.",
                Hint = $"Write (defunion {name.Name} ({bare} (value :type {variables[0]}))), with your own fields in place of value."
            }
        };
    }

    // (defrecord name [field...]) binds a constructor (name) and a predicate (name?) in the current scope.
    internal Symbol EvalDefrecord(List form, Environment env)
    {
        var (name, fields, written, isStruct, members) = ReadDefrecord(form, env);
        var context = LoadContext(null);
        var (undocumented, doc) = WithoutRecordDoc(form);
        var type = new RecordType(name.Name, fields, this)
        {
            Doc = doc, DefinedAt = name.Position,
            Scope = env, Space = env.ModuleName, IsStruct = isStruct,
            Members = members is null ? null : DescribeMembers(name.Name, members, env),
            Emit = record => DotNet.MakeRecords(context, record.Union?.Cases ?? [record], record.Union),
            UnionClass = union => FindUnion(union, env) is { } found ? ClassOf(found) : null,
            ClassOf = DeclarationClass
        };
        type.Check = values => CheckFields(type, values);
        var annotated = WrittenFields(form).ToArray();
        type.Types = [.. written.Select((w, i) => w is null ? null : Admitting(FieldType(type, fields[i], w, form, env), annotated[i], env))];
        type.Numbers = [.. type.Types.Select(d => d is null ? null : FractionalCarrier(d.Type))];
        var (bare, clauses) = WithoutMeta(undocumented);
        var vector = bare[isStruct ? 3 : 2];
        type.Declaration = TypeDef.Record(env.ModuleName ?? "", name.Name, () => TypeDefs.Fields(
            BindingList.Of(vector, "defrecord")!, [], symbol => MeaningIn(symbol, env), keyword => ConstraintNamedBy(keyword, env)));
        // Members are read and their functions made where they are written, so the class is made there too. Those that a
        // union gives its cases are made once every case is known, so that they can match on the union.
        type.SharedMembers = clauses.Any(c => c is { Count: > 1 } && c[1] is KeywordValue { Name: "later" });
        if (members is not null && !type.SharedMembers) Define(form, "defrecord", () => type.ClrType());
        var meta = new MetaSet();
        // What defunion writes says what the clause is of, where that is not the record: (:meta :case entry...), and
        // (:meta :union Name entry...).
        foreach (var clause in clauses)
            switch (clause.Count > 1 ? clause[1] : null)
            {
                case KeywordValue { Name: "union" } when clause[2] is Symbol union:
                    // A lone case may be named as its union is, and then both are said of one name.
                    var said = union.Name == name.Name ? meta : new MetaSet();
                    ReadMeta(Entries(clause, 3), said, "union", env);
                    if (said != meta) Annotate(env, union.Name, said, form.Position);
                    break;
                case KeywordValue { Name: "later" }:
                    break;
                case KeywordValue { Name: "case" }:
                    ReadMeta(Entries(clause, 2), meta, "case", env);
                    break;
                default:
                    ReadMeta(clause, meta, "record", env);
                    break;
            }
        foreach (var item in BindingList.Of(bare[isStruct ? 3 : 2], "defrecord")!)
            if (MetaClause.Strip(item) is (var field, { } said))
                ReadMeta(said, meta.Member(((Symbol)(field is List list ? list.First : field)).Name), "field", env);
        env.DefineType(type);
        _recordTypes[name.Name] = type;
        DefineRecordFunctions(type, env, form.Position);
        Annotate(env, name.Name, meta, form.Position);
        return name;
    }

    private static (List Left, System.Collections.Generic.List<List> Clauses) WithoutMeta(List form)
    {
        var clauses = new System.Collections.Generic.List<List>();
        while (MetaClause.Take(form, 2) is (var left, { } clause))
        {
            clauses.Add(clause);
            form = left;
        }

        return (form, clauses);
    }

    private static List Entries(List clause, int from) =>
        new([new KeywordValue("meta"), .. clause.ToArray()[from..]]) { Position = clause.Position };

    private Func<TypeBuilder, (TypeSpec, IMethodBodies)> DescribeMembers(string name, List members, Environment env) =>
        builder =>
        {
            // Asked as the class is made, when it is known whether the members are a union's.
            var reader = new TypeReader(this, env, _recordTypes.GetValueOrDefault(name)?.MembersForm ?? "defrecord");
            reader.Names[name] = builder;
            var spec = reader.ReadClass(members.Rest);
            var scope = new ClassScope { Type = builder };
            return (spec, new NamedBodies(this, EvalMethods(reader.Functions, reader.Taken, env, scope)));
        };

    // A record's field can be of the record itself, or of the union it is a case of, which have no names yet.
    private DeclaredParameter FieldType(RecordType record, string field, SExprBase written, List form, Environment env)
    {
        var space = env.ModuleName ?? "";
        // A union that is not made yet is generic where it was declared with variables, as (Tree A) writes it.
        TypeExpr Unmade(string name, DeclaredType type) =>
            _genericUnions.TryGetValue((space, name), out var variables) ? new GenericType(name, variables, type) : type;
        var type = TypeSyntax.Read(written, symbol => symbol.Name == record.Name
            ? Unmade(symbol.Name, new RunRecord(symbol.Name, record))
            : _pendingUnions.ContainsKey((space, symbol.Name))
                ? Unmade(symbol.Name, new DeclaredUnion(symbol.Name, CaseTest(space, symbol.Name)))
                : OfItself(record, symbol, env) ?? TypeNamedBy(symbol, env), constraint => ConstraintNamedBy(constraint, env));
        return Declare(field, written, type, form);
    }

    // A .NET generic type of the record itself, such as List<node> in node, or of the union that it is a case of, can
    // only be found once the class is made.
    private DeclaredType? OfItself(RecordType record, Symbol written, Environment env)
    {
        if (!written.Name.Contains('<')) return null;
        var name = ExpandTypeName(written, env);
        var space = env.ModuleName ?? "";
        // Only as a type argument of a .NET type: on its own a union is applied as (Tree A).
        var outer = WithoutTypeArguments(name);
        if (_pendingUnions.ContainsKey((space, outer))) return null;
        var self = _pendingUnions.Keys.Where(k => k.Space == space).Select(k => k.Name).Append(record.Name)
            .FirstOrDefault(n => DotNet.GenericOf(name, n, typeof(object), argument => Takes(n, argument)) is not null);
        if (self is null) return null;
        var own = self == record.Name;
        // Another union of the file may not be declared yet when a value is made.
        return new DeclaredUnion(name, new BuiltinFunction(name, (args, _) => Boolean(
            (own ? record.ClrType() : record.UnionClass!(self)) is { } made
            && DotNet.GenericOf(name, self, made) is { } wanted
            && DotNet.TryConvert(args[0], wanted, out DotNet.Converted _))));

        bool Takes(string union, string argument) =>
            _genericUnions.TryGetValue((space, union), out var variables) && variables.Contains(argument)
            || NamesAType(argument, env);
    }

    private readonly ConcurrentDictionary<(string Space, string Name), bool> _pendingUnions = new();

    // The unions of records, by module and name, whose classes are made together.
    private readonly ConcurrentDictionary<(string Space, string Name), RecordUnion> _unions = new();

    // The union that a name stands for where it is written: that of the module, or else the only one of the name.
    private RecordUnion? FindUnion(string name, Environment env)
    {
        // A declaration that is in scope says which module's it is, whatever it is called here.
        if (env.LookupDeclaration(name) is { Kind: TypeDefKind.Sum } declared
            && _unions.TryGetValue((declared.Module, declared.Name), out var union))
            return union;
        name = name[(name.LastIndexOf('/') + 1)..];
        if (_unions.TryGetValue((env.ModuleName ?? "", name), out var own)) return own;
        var found = _unions.Where(u => u.Key.Name == name).Take(2).ToList();
        return found is [var only] ? only.Value : null;
    }

    // The class of the record or union of records that a name stands for, or null.
    private Type? RecordClass(string name, Environment env) =>
        env.TryLookupType(name, out var record) ? record.ClrType()
        : FindUnion(name, env) is { } union
          && (env.LookupDeclaration(name) is { Kind: TypeDefKind.Sum } || env.TryLookup(name + "?", out _)) ? ClassOf(union)
        : null;

    private readonly ConcurrentDictionary<Type, string> _recordClassNames = new();

    // The class of a generic union is the same whatever it is applied to, so Tree<Integer> is the class of Tree.
    internal string? GenericUnionName(string written, Environment env)
    {
        if (!TypeNames.TrySplitGeneric(written, out _, out var arguments)) return null;
        var name = WithoutTypeArguments(written);
        var key = (env.ModuleName ?? "", name);
        // The module's own union of the name comes first, which has no class yet while it is being declared.
        if (!_genericUnions.ContainsKey(key) && !_pendingUnions.ContainsKey(key) && FindUnion(name, env) is { } union)
            key = (union.Space ?? "", union.Name);
        return _genericUnions.TryGetValue(key, out var variables)
               && variables.Count == arguments.Count
               && arguments.All(a => NamesAType(a, env))
            ? name
            : null;
    }

    // Whether a union can be applied to what is written, which may be a Lispish type that .NET has no name for.
    private bool NamesAType(string written, Environment env)
    {
        if (BuiltInType.All.ContainsKey(written)) return true;
        if (TypeNames.TrySplitGeneric(written, out _, out var arguments)
            && BuiltInType.All.ContainsKey(WithoutTypeArguments(written)))
            return BuiltInType.WrongArguments(written) is null
                   && arguments.All(a => NamesAType(a, env));
        return DotNet.TryFindType(ExpandArgument(written, env, null, null), out _);
    }

    internal string? RecordClassName(string name, Environment env)
    {
        if (BuiltInType.All.ContainsKey(name)) return null;
        // What is being made has no class to name yet, and asking would make it again.
        if (env.TryLookupType(name, out var record) ? DotNet.IsMaking(record)
            : FindUnion(name, env)?.Cases.Any(DotNet.IsMaking) == true) return null;
        return RecordClass(name, env) is { } type
            ? _recordClassNames.GetOrAdd(type, made => Made(DotNet.PublishRecord(name, made)))
            : null;
    }

    private static Type ClassOf(RecordUnion union)
    {
        union.Cases[0].ClrType();
        return union.Base!;
    }

    // The declarations whose classes are being made for another's attribute, which may lead back to them.
    [ThreadStatic] private static HashSet<TypeDef>? _referring;

    // The class of a declaration, or null where it has none yet or it is being made, and the attribute that refers to it
    // has its name alone.
    private Type? DeclarationClass(TypeDef definition)
    {
        var referring = _referring ??= new(ReferenceEqualityComparer.Instance);
        if (!referring.Add(definition)) return null;
        try
        {
            return definition.Kind switch
            {
                TypeDefKind.Sum => _unions.TryGetValue((definition.Module, definition.Name), out var union)
                                   && definition.Equals(union.Cases[0].Sum) && !DotNet.IsMaking(union.Cases[0]) ? ClassOf(union) : null,
                TypeDefKind.Record => _recordTypes.TryGetValue(definition.Name, out var record)
                                      && definition.Equals(record.Declaration) && !DotNet.IsMaking(record) ? record.ClrType() : null,
                _ => null
            };
        }
        finally
        {
            referring.Remove(definition);
        }
    }

    private static BuiltinFunction CaseTest(string space, string union) => new(union + "?", (args, _) =>
        Boolean(Admit.IsCaseOf(args[0], space, union))) { TestsUnion = (space, union) };

    // The record types by name, whichever scope defined them, for (record-fields "name"), which match reads at expansion.
    private readonly ConcurrentDictionary<string, RecordType> _recordTypes = new();

    // (record-fields "name") is the names of the fields of the record that defrecord last made with that name, or nil.
    private void DefineRecordFields() => DefineBuiltin("record-fields", args => args switch
    {
        [StringValue name] => _recordTypes.TryGetValue(name.Value, out var type)
            ? type.Fields.Reverse().Aggregate(List.Empty, (list, field) => List.Cons(new StringValue(field), list))
            : NilValue.Instance,
        _ => throw EvalException.Misused("record-fields expects (record-fields \"name\")")
    },
            signature: ["\"name\""], doc: "The names of the fields of the record that defrecord last made with that name, as strings, or nil.");

    /// <summary>The fields of each record that has been defined, for completion.</summary>
    internal IEnumerable<(string Record, string Field)> RecordFields() =>
        _recordTypes.Values.SelectMany(type => type.Fields.Select(field => (type.Name, field)));

    // (record-of x) is the record that a name stands for where the macro being expanded was called, as a list of a number
    // for its type, its name and its fields, or nil. The name is found by its test, name?, which is what the code that match
    // makes calls, so a record is seen as that code will see it. x can also be such a test itself.
    private void DefineRecordOf() => DefineBuiltin("record-of", args => args switch
    {
        [BuiltinFunction test] => DescribeRecord(test.Tests),
        [Symbol name] => DescribeRecord(FindRecord(name)),
        _ => throw EvalException.Misused("record-of expects a name or a record's test")
    },
            signature: ["name"], doc: "A list of a number that tells a record type apart, its name and its fields, for the record that name? tests for where the macro being expanded was called, or nil. It also takes the test itself.");

    private RecordType? FindRecord(Symbol name)
    {
        var (first, then) = ScopesOf(name, _expandingIn ?? _global);
        var test = name.Name + "?";
        return (first.TryLookup(test, out var value) || then?.TryLookup(test, out value) == true)
               && value is BuiltinFunction { Tests: var tested }
            ? tested
            : null;
    }

    private static SExprBase DescribeRecord(RecordType? type) => type is null
        ? NilValue.Instance
        : List.Cons(Numbers.Int(type.Id), List.Cons(new StringValue(type.Name),
            type.Fields.Reverse().Aggregate(List.Empty, (list, field) => List.Cons(new StringValue(field), list))));

    // (calling-module) is the name of the module that the macro being expanded was called in, or "" outside any.
    private void DefineCallingModule() => DefineBuiltin("calling-module", args => args.Count == 0
        ? new StringValue(_expandingIn?.ModuleName ?? "")
        : throw EvalException.Misused("calling-module takes no arguments"),
            signature: [], doc: "The name of the module where the macro being expanded was called, or \"\" outside a module.");

    // (forget-record "name") stops record-fields from answering for the name, as when a union of records is defined
    // again as a union of types, and a case's name is to be read as a type.
    private void DefineForgetRecord() => DefineBuiltin("forget-record", args => args switch
    {
        [StringValue name] => Boolean(ForgetRecord(name.Value)),
        _ => throw EvalException.Misused("forget-record expects (forget-record \"name\")")
    },
            signature: ["\"name\""], doc: "Stops record-fields from answering for the name, and says whether it did.");

    private bool ForgetRecord(string name)
    {
        if (!_recordTypes.TryRemove(name, out var type)) return false;
        type.Retired = true;
        return true;
    }

    private void DefineRecordFunctions(RecordType type, Environment env, SourcePosition definedAt)
    {
        env.Define(type.Name, new BuiltinFunction(type.Name, (args, at) => args.Count == type.Fields.Length
            ? new RecordValue(type, CheckFields(type, args)) { Position = at }
            : throw WrongArity(type, args.Count, definedAt))
            {
                Signature = CallSignature.Of(type.Name, type.Fields), Doc = type.Doc ?? $"Makes {Inference.Article($"{type.Name} record")} from its fields.",
                Makes = type
            });
        DefineRecordPredicate(type, env);
    }

    private static void DefineRecordPredicate(RecordType type, Environment env)
    {
        var predicate = type.Predicate;
        env.Define(predicate, new BuiltinFunction(predicate, (args, _) => args.Count == 1
            ? Boolean(args[0] is RecordValue record && record.Type == type)
            : throw EvalException.Misused($"{predicate} takes exactly one argument"))
            { Signature = new CallSignature(predicate, ["x"]), Doc = $"True if x is a {type.Name}.", Tests = type });
    }

    // (with record :field value...) is a copy of the record with those fields changed, as C#'s with is.
    private void DefineWith() => DefineBuiltin("with", With,
        signature: ["record", "& changes"],
        doc: "A copy of the record with the named fields changed, as in (with book :pages 500).");

    private SExprBase With(IReadOnlyList<SExprBase> args, SourcePosition at)
    {
        if (args.Count % 2 == 0) throw EvalException.Misused("with expects (with record :field value ...)");
        if (args[0] is not RecordValue { Type.Scope: not null } record)
            throw NotA(0, "with", "a record", args[0], "Give with the record to copy first, as in (with book :pages 500).");

        var type = record.Type;
        var values = record.Values.ToArray();
        var from = Enumerable.Repeat(0, values.Length).ToArray();
        for (var i = 1; i < args.Count; i += 2)
        {
            if (args[i] is not KeywordValue key)
                throw NotA(i, "with", "a field name", args[i], "Name each field to change, as in (with book :pages 500).");
            var field = type.Fields.IndexOf(key.Name);
            if (field < 0) throw UnknownField("with", key, type, i);
            (values[field], from[field]) = (args[i + 1], i + 1);
        }

        // A field that is kept was let in when it was given, and may have been converted since.
        return new RecordValue(type, CheckFields(type, values, i => from[i], i => from[i] == 0)) { Position = at };
    }

    // The .NET type of a field whose numbers are not whole, or null.
    private static Type? FractionalCarrier(TypeExpr type)
    {
        var carrier = TypeRules.Carry(type).Carrier;
        var number = System.Nullable.GetUnderlyingType(carrier) ?? carrier;
        return number == typeof(float) || number == typeof(double) || number == typeof(decimal) ? number : null;
    }

    private bool? FieldsFit(RecordType type, SExprBase[] values, Func<int, bool>? isKept)
    {
        if (!AnyHoldsCell(type.Types)) return null;
        var plan = new ClaimPlan();
        // A copy, as a field that is refused is looked at again as it was given.
        var arrived = values.ToArray();
        for (var i = 0; i < type.Types.Length; i++)
        {
            if (type.Types[i] is not { } declared) continue;
            var asked = Asked(declared, i, isKept);
            if (!Arrives(asked, ref arrived[i], type.Scope!, default, converts: true, out _)) return false;
            Rehearse(plan, type.Name, arrived[i], asked, type.Scope!, default, default);
        }

        arrived.CopyTo(values, 0);
        return true;
    }

    // A field that with keeps was let in when it was given, so it is not asked again how it arrived.
    private static DeclaredParameter Asked(DeclaredParameter field, int i, Func<int, bool>? isKept) =>
        field.Admission is not null && isKept?.Invoke(i) == true ? field with { Admission = null } : field;

    // The arguments as the fields of a new record, once each has been checked against its declared type.
    private ImmutableArray<SExprBase> CheckFields(RecordType type, IReadOnlyList<SExprBase> args, Func<int, int>? argumentOf = null,
        Func<int, bool>? isKept = null)
    {
        if (type.MembersFailed)
            throw new EvalException(
                $"{type.Name}: cannot be made, as the members of its union failed", default)
            {
                Explain = _ => new Diagnostic("Union not defined")
                {
                    Primary = new Label(default, $"the members failed when {type.Name} was defined"),
                    Hint = "Put right what the defunion reported, and run it again."
                }
            };
        var values = args.ToArray();
        // As for the arguments of a call, no field's container is claimed until every field is known to fit.
        // Null where no field holds a container. Otherwise whether every field fits, as only then is any claimed.
        var allFit = FieldsFit(type, values, isKept);
        for (var i = 0; i < type.Types.Length; i++)
        {
            if (type.Types[i] is not { } declared) continue;
            var given = values[i];
            var fits = allFit == true;
            ImplicitConversion.Outcome? tried = null;
            if (!fits) fits = Arrives(Asked(declared, i, isKept), ref values[i], type.Scope!, default, converts: true, out tried);
            if (fits && allFit != false) fits = Claim(values[i], declared.Type, declared, type.Scope!, default);

            if (!fits)
            {
                if (Unconverted(type.Name, declared.Name, declared, given, tried, null, default, argumentOf?.Invoke(i) ?? i) is { } unconverted)
                    throw unconverted;
                var found = Admit.FirstRefusal(values[i], declared.Type, written: false);
                if (found is { Trouble: Trouble.MissingKey or Trouble.Count })
                    throw EvalException.Blaming(
                        $"{type.Name}: {Where(found, declared.Name)} {Lacks(found)}",
                        new Blame(argumentOf?.Invoke(i) ?? i, type.Name, declared.Written, values[i])
                        {
                            Fault = (found.Trouble == Trouble.Count ? "Wrong number of items" : "Missing key",
                                $"{Where(found, declared.Name)} {Lacks(found)}"),
                            Hint = Remedy(found)
                        });
                var inside = found is { Trouble: Trouble.Wrong, Path.Count: > 0 } ? found : null;
                var said = inside is null ? declared : declared with { Type = inside.Type, Written = inside.Type.ToString() };
                var refused = inside?.Value ?? values[i];
                var where = inside is null ? declared.Name : Where(inside, declared.Name);
                var (shown, kind, expected, must) = Said(said, refused);
                throw EvalException.Blaming($"{type.Name}: {where} {must}, but was given {shown}, {kind}",
                    new Blame(argumentOf?.Invoke(i) ?? i, type.Name, expected, values[i])
                    {
                        Fault = (TitleFor(said.Type, refused), inside is null ? $"this is {kind}" : $"{where} is {kind}"),
                        Wanted = ($"{type.Name} expects {where} to be:", WithDefinition(said.Type, expected), shown),
                        Within = inside is null ? null : inside.PositionIn,
                        Hint = inside is null || said.Type is DeclaredProtocol ? Advice(said, refused)
                            : refused is NilValue ? $"To let it be nil, declare it as (or {said.Written} nil)."
                            : ConvertingNumber(said.Type, refused, default)?.Hint ?? "Give a value that fits, or change the declared type."
                    });
            }

            values[i] = Hold(type.Name, declared, Converted(values[i], declared.Type), type.Scope!);
            // A number is held as the kind the field declares, which is what C# is given.
            if (type.Numbers[i] is { } number && DotNet.TryConvert(values[i], number, out var converted))
                values[i] = DotNet.ToLispish(converted.Value);
            // What is yet to be made of a lazy sequence of containers is claimed as it is used.
            if (LazyItemsOf(declared.Type) is { } item && HoldsCell(item))
                values[i] = Checking(type.Name, declared, values[i], type.Scope!, default);
        }

        return ImmutableCollectionsMarshal.AsImmutableArray(values);
    }
}

/// <summary>A <c>defrecord</c> as it is written.</summary>
internal sealed record RecordShape(
    Symbol Name, ImmutableArray<string> Fields, ImmutableArray<SExprBase?> Types, bool IsStruct, List? Members);
