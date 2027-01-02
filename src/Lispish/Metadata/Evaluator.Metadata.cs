using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Lispish;

// Declares metadata keys, reads (:meta ...) where a definition is made, and keeps what was said of each definition.
public sealed partial class Evaluator
{
    internal const string DefmetaUsage = "(defmeta name [doc] [parameter...] :on #{:function ...} [:repeats true])";

    internal static readonly string[] MetaTargets =
        ["function", "macro", "value", "record", "union", "case", "enum", "enum-value", "class", "field", "parameter", "module"];

    // By the scope that defines a name, and by the value, for a function that is passed around.
    private readonly ConditionalWeakTable<Environment, ConcurrentDictionary<string, MetaSet>> _namedMeta = [];
    private readonly ConditionalWeakTable<SExprBase, MetaSet> _valueMeta = [];

    /// <summary>What the clause of a form that starts with this is on, or null where it takes none of its own.</summary>
    internal static string? MetaTargetOf(string head) => head switch
    {
        _ when DefinitionHeads.IsDefn(head) && head != "defmeta" => "function",
        "def" => "value",
        "defmacro" => "macro",
        "defrecord" => "record",
        "defunion" => "union",
        "defenum" => "enum",
        "defclass" or "definterface" or "defendpoints" => "class",
        _ => null
    };

    internal static bool IsBuiltInMetaKey(string name) => name is "doc" or "since" or "deprecated" or "private";

    private Dictionary<string, MetaKey>? _builtInKeys;

    internal Dictionary<string, MetaKey> BuiltInMetaKeys => _builtInKeys ??= new[]
    {
        BuiltInKey("doc", "[text]", "[(text :type String)]", "What the definition does, where it has no doc string.",
            "function", "macro", "value"),
        BuiltInKey("since", "[version]", "[(version :type String)]", "The version that the definition was added in.",
            MetaTargets),
        BuiltInKey("deprecated", "[since [:use name]]", "[(since :type String) &key (use nil)]",
            "Keeps the definition working, and says once that it is used.", "function", "macro"),
        BuiltInKey("private", "[]", "[]", "A module cannot export the definition.", "function", "macro", "value")
    }.ToDictionary(k => k.Name, StringComparer.Ordinal);

    private MetaKey BuiltInKey(string name, string signature, string parameters, string doc, params string[] targets)
    {
        var list = BindingList.Of(Parser.ParseAll(parameters)[0], "defmeta")!;
        return new MetaKey(name, KeyShape(name, list, doc, _core, default), [.. targets], Repeats: false);
    }

    // A key is called like a function of its parameters, which gives the values by name, and checks their types.
    private ClosureValue KeyShape(string name, List parameters, string? doc, Environment env, SourcePosition at)
    {
        var closure = MakeClosure(name, parameters, BindingList.Build([NilValue.Instance], at), env, at);
        var map = closure.Parameters.ToImmutableDictionary(
            p => (SExprBase)new KeywordValue(p), p => (SExprBase)new Symbol(p));
        return closure with { Body = [new MapValue(map)], Doc = doc, DefinedAt = at };
    }

    /// <summary>The parts of <c>defmeta</c>, checked as far as they can be without running it.</summary>
    internal static (Symbol Name, string? Doc, List Parameters, ImmutableArray<string> Targets, bool Repeats) ReadDefmeta(
        List form)
    {
        var at = DefnLayout.ParametersAt(form);
        if (form.Count < at + 3 || form[1] is not Symbol { Package: null } name
            || BindingList.Of(form[at], "defmeta") is not { } parameters)
            throw MetaProblem($"defmeta expects {DefmetaUsage}", form.Position, "Bad metadata key",
                "this does not declare a key", "Give its name, its parameters and what it goes on, as in (defmeta owner [(team :type String)] :on #{:function}).");

        ImmutableArray<string>? targets = null;
        var repeats = false;
        var options = form.ToArray()[(at + 1)..];
        for (var i = 0; i < options.Length; i += 2)
        {
            var value = i + 1 < options.Length ? options[i + 1] : null;
            switch (options[i])
            {
                case KeywordValue { Name: "on" } when value is SetValue set:
                    var found = new System.Collections.Generic.List<string>();
                    for (var rest = set.Members(); rest.TryUncons(out var item, out var next); rest = next)
                        found.Add(item is KeywordValue k && MetaTargets.Contains(k.Name)
                            ? k.Name
                            : throw MetaProblem($"defmeta: unknown target {item.ToSyntax()}",
                                item.Position.IsKnown ? item.Position : set.Position, "Unknown metadata target",
                                "metadata cannot go on this",
                                $"A target is one of {Suggest.Join([.. MetaTargets.Select(t => ":" + t)])}."));
                    targets = [.. found];
                    break;
                case KeywordValue { Name: "repeats" } when value is BooleanValue flag:
                    repeats = flag.Value;
                    break;
                default:
                    throw MetaProblem($"defmeta: unexpected {options[i].ToSyntax()}",
                        options[i].Position.IsKnown ? options[i].Position : form.Position, "Bad metadata key",
                        "this is not an option of defmeta", "After the parameters write :on with a set of targets, and :repeats true if it can be written twice.");
            }
        }

        return targets is { Length: > 0 } on
            ? (name, DefnLayout.Doc(form), parameters, on, repeats)
            : throw MetaProblem($"defmeta: {name.Name} needs :on", name.Position, "Bad metadata key",
                "this key goes on nothing", "Say what it goes on, as in :on #{:function}.");
    }

    internal static EvalException MetaProblem(string message, SourcePosition at, string title, string label, string hint) =>
        new(message, at)
        {
            Explain = _ => new Diagnostic(title) { Primary = new Label(default, label), Hint = hint }
        };

    internal Symbol EvalDefmeta(List form, Environment env)
    {
        var (name, doc, parameters, targets, repeats) = ReadDefmeta(form);
        RequireBindable(name, env);
        var shape = KeyShape(name.Name, parameters, doc, env, name.Position);
        env.DefineChecked(name.Name, new MetaKey(name.Name, shape, targets, repeats));
        return name;
    }

    private MetaKey? FindMetaKey(string name, Environment env) =>
        env.TryLookup(name, out var value) && value is MetaKey key ? key : BuiltInMetaKeys.GetValueOrDefault(name);

    internal static EvalException UnknownMetaKey(Symbol written, IEnumerable<string> known)
    {
        var near = Suggest.Similar(written.Name, [.. known]).ToList();
        return MetaProblem($"no metadata key is named {written.Name}", written.Position, "Unknown metadata key",
            $"no metadata key is named {written.Name}",
            Suggest.DidYouMean(near) ?? $"Declare it with (defmeta {written.Name} [parameter...] :on #{{...}}).");
    }

    internal static EvalException WrongMetaTarget(Symbol written, IEnumerable<string> targets, string target) =>
        MetaProblem($"{written.Name} cannot go on {An(target)}", written.Position, "Wrong place for metadata",
            $"this cannot go on {An(target)}", $"{written.Name} goes on {Suggest.Join([.. targets.Select(t => ":" + t)])}.");

    internal static EvalException RepeatedMetaKey(Symbol written) =>
        MetaProblem($"{written.Name} is written twice", written.Position, "Metadata written twice",
            $"{written.Name} is already given", "Keep one, or declare the key with :repeats true.");

    private static string An(string target) => (target[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an " : "a ") + target;

    /// <summary>An entry as it has to be written: a call of a key.</summary>
    internal static (Symbol Head, List Call) MetaEntry(SExprBase entry) =>
        entry is List { IsEmpty: false, First: Symbol head } call
            ? (head, call)
            : throw MetaProblem($"an entry of :meta is (key argument...), got {entry.ToSyntax()}", entry.Position,
                "Bad metadata", "this is not an entry", "Write each entry as a call of its key, as in (:meta (since \"1.0\")).");

    private IEnumerable<string> KeyNames(Environment env) =>
        BuiltInMetaKeys.Keys.Concat(env.Bindings().Where(b => b.Value is MetaKey).Select(b => b.Name));

    // Adds what one entry says to a set. The values are literals, so nothing of the program runs.
    private void AddMeta(MetaSet set, SExprBase entry, string target, Environment env)
    {
        var (head, call) = MetaEntry(entry);
        var key = FindMetaKey(head.Name, env)
            ?? throw (FindAttribute(head, env) is null
                ? UnknownMetaKey(head, KeyNames(env))
                : MetaProblem($"{head.Name} is a .NET attribute, which cannot go on {An(target)}", head.Position,
                    "Wrong place for metadata", "an attribute goes on a class, or a member or parameter of one",
                    "Declare a Lispish key with defmeta for what is said of this."));
        if (!key.Targets.Contains(target)) throw WrongMetaTarget(head, key.Targets, target);
        if (!key.Repeats && set.Has(key)) throw RepeatedMetaKey(head);

        var scope = new Environment(env);
        scope.Define(head.Name, key.Shape);
        var arguments = call.Rest.ToArray().Select(a => Literal(a, env));
        set.Entries.Add((key, Eval(new List([head, .. arguments]) { Position = call.Position }, scope)));
    }

    // What is written, quoted where evaluating it would not give it back.
    private static SExprBase Literal(SExprBase written, Environment env)
    {
        RequireLiteral(written);
        return TypeSyntax.IsLiteral(written)
            ? written
            : new List([new Symbol("quote"), written]) { Position = written.Position };
    }

    internal static void RequireLiteral(SExprBase written)
    {
        switch (written)
        {
            case VectorValue vector:
                foreach (var item in vector.Items) RequireLiteral(item);
                break;
            case MapValue map:
                foreach (var (key, value) in map.Items) { RequireLiteral(key); RequireLiteral(value); }
                break;
            case Symbol:
                break;
            default:
                if (!TypeSyntax.IsLiteral(written))
                    throw MetaProblem($"a value of metadata has to be written out, got {written.ToSyntax()}",
                        written.Position, "Bad metadata", "this would have to be run",
                        "Write a string, number, keyword, name, or a vector or map of these.");
                break;
        }
    }

    /// <summary>Reads the entries of a (:meta ...) clause into a set, for something of the given target.</summary>
    internal void ReadMeta(List? clause, MetaSet set, string target, Environment env)
    {
        if (clause is null) return;
        foreach (var entry in clause.Rest) AddMeta(set, entry, target, env);
    }

    /// <summary>Reads the (:meta ...) of each parameter into the members of a set.</summary>
    internal void ReadParameterMeta(List parameters, MetaSet set, Environment env)
    {
        foreach (var written in parameters)
        {
            var (bare, clause) = MetaClause.Strip(written);
            if (clause is null) continue;
            var named = bare is List { IsEmpty: false } pair ? pair.First : bare;
            if (named is Symbol name) ReadMeta(clause, set.Member(name.Name), "parameter", env);
        }
    }

    /// <summary>Keeps the metadata of a name that was just defined, and does what the built-in keys ask.</summary>
    internal void Annotate(Environment env, string name, MetaSet set, SourcePosition at)
    {
        var names = _namedMeta.GetOrCreateValue(env);
        if (set.IsEmpty)
        {
            names.TryRemove(name, out _);
            return;
        }

        names[name] = set;
        if (!env.TryLookup(name, out var value)) return;
        if (TextOf(set, "doc", "text") is { } doc)
            env.Define(name, value = value switch
            {
                ClosureValue { Doc: null } closure => closure with { Doc = doc },
                MacroValue { Doc: null } macro => macro with { Doc = doc },
                _ => value
            });
        if (value is ClosureValue or MacroValue or GenericFunction or BuiltinFunction)
            _valueMeta.TryAdd(Unheld(value), set); // An alias does not change what the function says of itself.
        if (TextOf(set, "deprecated", "since") is { } since)
        {
            var use = Given(set, "deprecated", "use");
            var call = new System.Collections.Generic.List<SExprBase>
                { new Symbol("deprecate"), new Symbol(name), new KeywordValue("since"), new StringValue(since) };
            if (use is not (null or NilValue)) call.AddRange([new KeywordValue("use"), use]);
            Eval(new List([.. call]) { Position = at }, env);
            if (env.TryLookup(name, out var deprecated)) _valueMeta.TryAdd(Unheld(deprecated), set);
        }
    }

    private SExprBase? Given(MetaSet set, string key, string parameter) =>
        set.Of(BuiltInMetaKeys[key]) is MapValue map && map.Items.TryGetValue(new KeywordValue(parameter), out var value)
            ? value
            : null;

    private string? TextOf(MetaSet set, string key, string parameter) => (Given(set, key, parameter) as StringValue)?.Value;

    private string? MetaDocOf(string name, Environment env) =>
        NamedMeta(name, env) is { } set ? TextOf(set, "doc", "text") : null;

    // By the module's name, which is not bound to anything.
    private readonly ConcurrentDictionary<string, MetaSet> _moduleMeta = new(StringComparer.Ordinal);

    private void ReadModuleMeta(string module, List? clause, Environment scope)
    {
        var set = new MetaSet();
        ReadMeta(clause, set, "module", scope);
        if (set.IsEmpty) _moduleMeta.TryRemove(module, out _);
        else _moduleMeta[module] = set;
    }

    private bool IsPrivate(Environment env, string name) =>
        _namedMeta.TryGetValue(env, out var names) && names.TryGetValue(name, out var set)
        && set.Has(BuiltInMetaKeys["private"]);

    private MetaSet? NamedMeta(string name, Environment env)
    {
        if (name.IndexOf('/') is var slash and > 0 && env.TryLookupModuleAlias(name[..slash], out var module))
            return NamedMeta(name[(slash + 1)..], module.Scope);
        if (env.TryLookupQualifiedModule(name, out var required, out var member)) return NamedMeta(member, required.Scope);
        for (var scope = env; scope is not null; scope = scope.Parent)
        {
            if (_namedMeta.TryGetValue(scope, out var names) && names.TryGetValue(name, out var set)) return set;
            if (scope.OwnCell(name) is not null) return null;
        }

        return null;
    }

    // What x names: a definition, a value that is one, what (names) gave, or a field or parameter as in f.name.
    internal MetaSet? MetaOf(SExprBase written, Environment env)
    {
        if (written is Symbol symbol && !env.TryLookup(symbol.Name, out _))
        {
            if (env.TryLookupType(symbol.Name, out _)) return NamedMeta(symbol.Name, env);
            if (NamedMeta(symbol.Name, env) is { } own) return own;
            if (_moduleMeta.TryGetValue(symbol.Name, out var module)) return module;
            // An enum or a union is a name of a type with no value of its own.
            if (env.TryLookupAlias(symbol.Name, out _) || IsUnionName(symbol.Name, env)) return null;
            var dot = symbol.Name.LastIndexOf('.');
            if (dot > 0)
                return MetaOf(new Symbol(symbol.Name[..dot]) { Position = symbol.Position }, env)
                    ?.Members.GetValueOrDefault(symbol.Name[(dot + 1)..]);
        }

        if (written is Symbol defined && NamedMeta(defined.Name, env) is { } said) return said;
        var value = Eval(written, env);
        if (value is RecordValue { Type: var type } record && type == _nameType && record.Values[0] is Symbol named)
            return NamedMeta(named.Name, env);
        if (value is ClosureValue or MacroValue or GenericFunction or BuiltinFunction
            && _valueMeta.TryGetValue(Unheld(value), out var found))
            return found;
        return null;
    }

    internal MetaKey KeyWritten(SExprBase written, Environment env)
    {
        if (written is Symbol symbol && FindMetaKey(symbol.Name, env) is { } key) return key;
        return Eval(written, env) as MetaKey
            ?? throw MetaProblem($"{written.ToSyntax()} is not a metadata key", written.Position, "Not a metadata key",
                "this is not a key", "Name a key that defmeta declared, or doc, since, deprecated or private.");
    }

    // (meta x) is every key of x and what it was given.
    internal SExprBase EvalMeta(SExprBase written, Environment env) =>
        MetaOf(written, env) is { Entries.Count: > 0 } set
            ? new MapValue(set.Entries.Select(e => e.Key).Distinct().ToImmutableDictionary(
                k => (SExprBase)new KeywordValue(k.Name), set.Of))
            : NilValue.Instance;

    /// <summary>The keys that have been declared at the top level.</summary>
    internal IEnumerable<MetaKey> GlobalMetaKeys() => (_replScope ?? _global).Bindings().Select(b => b.Value).OfType<MetaKey>();

    private void DefineMetaKeys() => DefineBuiltin("meta-keys", args =>
    {
        if (args is not [KeywordValue target] || !MetaTargets.Contains(target.Name))
            throw MetaProblem($"meta-keys expects a target, such as :function, got {string.Join(' ', args.Select(a => a.ToSyntax()))}",
                default, "Unknown metadata target", "metadata cannot go on this",
                $"A target is one of {string.Join(' ', MetaTargets.Select(t => ":" + t))}.");
        var scope = _replScope ?? _global;
        var declared = scope.Bindings().Select(b => b.Value).OfType<MetaKey>();
        return new List(declared.Concat(BuiltInMetaKeys.Values).Where(k => k.Targets.Contains(target.Name))
            .OrderBy(k => k.Name, StringComparer.Ordinal)
            .Select(k => (SExprBase)new MapValue(ImmutableDictionary<SExprBase, SExprBase>.Empty
                .Add(new KeywordValue("name"), new Symbol(k.Name))
                .Add(new KeywordValue("doc"), k.Doc is { } doc ? new StringValue(doc) : NilValue.Instance)))
            .ToArray());
    }, signature: ["target"], doc: "The metadata keys that can go on a target, such as :function or :record, with their docs.");
}
