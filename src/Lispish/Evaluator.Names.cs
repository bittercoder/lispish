using Lispish.LanguageServer;
namespace Lispish;

public sealed partial class Evaluator
{
    internal static readonly string[] Kinds =
        ["special-form", "macro", "function", "generic", "protocol", "record-type", "built-in-type", "type-alias", "value"];

    private RecordType _nameType = null!;

    private void DefineNames()
    {
        // (doc-string 'name) is what (doc name) prints: the signature, or the kind if it has none, then the doc.
        DefineBuiltin("doc-string", args =>
        {
            var env = _replScope ?? _global;
            var name = args.Count != 1 ? null
                : args[0] is Symbol symbol ? symbol.Package is null ? symbol.Name : $"{symbol.Package}:{symbol.Name}"
                : args[0] is StringValue text ? text.Value
                : null;
            if (name is null && args.Count == 1 && TypeNamedByValue(args[0], env) is var (typed, scope))
                (name, env) = (typed.Name, scope);
            if (name is null) throw EvalException.Misused("doc-string expects (doc-string 'name)");
            return new StringValue(DocText(name, env)
                ?? throw new EvalException($"doc-string: {name} is not defined", default));
        },
            signature: ["name"], doc: "What doc prints of a name: how it is written or what kind of type it is, its types and effect, what it does if that was written, its metadata and where it is defined.");
        _nameType = new RecordType("lispish-name", ["name", "kind"], this) { Printer = PrintName };
        _core.DefineType(_nameType);
        DefineRecordPredicate(_nameType, _core);
    }

    private string? DocText(string name, Environment env)
    {
        if (env.TryLookup(name, out var held) && TypeNamedByValue(held, env) is var (typed, scope))
            (name, env) = (typed.Name, scope);
        if (name.IndexOf(':') is var colon and > 0)
        {
            var ways = DotNetSignatures(name[..colon], name[(colon + 1)..], env);
            return ways.Count == 0 ? DescribeMember(name[..colon], name[(colon + 1)..], env)
                : Lines([.. ways.Select(DotNetText), EffectLine(ways[0].Effect)]);
        }

        if (FormOf(name) is null && DescribeTypeOrKey(name, env) is { } described) return described;
        var bound = TryLookupNamed(name, env, out var value);
        // A macro is brief in a list of names, but how it is written is what its doc is read for.
        var written = bound && value is MacroValue macro
            ? macro.Shape is { } shape
                ? MacroShape.Named(shape, name).Signature
                : $"({string.Join(" ", macro.Parameters.Select(p => p.ToSyntax()).Prepend(name))})"
            : Brief(name);
        if (written is null) return null;
        var own = FormOf(name) is null && bound && value is ClosureValue or GenericFunction && !IsLibrarys(name, value);
        var effect = own ? EffectsOf(value, name, env).Effect : Effect.Unknown;
        return Lines(written, TypeNoteOf(name, sayUnknown: false),
            EffectLine(effect), DocOf(name), own ? MetaLine(name, env) : null,
            own ? PlaceLine((value as ClosureValue)?.DefinedAt ?? (value as GenericFunction)?.DefinedAt ?? default) : null);
    }

    // Whose definitions code that is typed at the session may use.
    internal Environment SessionScope => _replScope ?? _global;

    /// <summary>What is said of the types of what a name at the top level calls, or null.</summary>
    internal string? TypeNoteOf(string name, bool sayUnknown = true)
    {
        if (FormOf(name) is not null) return null;
        var ways = SignaturesOf(name);
        return ways is [var signature] ? signature.TypeNote(sayUnknown) : null;
    }

    // (names [:kind...] [option...]) lists what can be named where it is called.
    internal List EvalNames(List list, Environment env)
    {
        var (asked, written, accepting, returning) = SplitNamesOptions(list.Rest);
        var filters = new[] { (Written: accepting, Accepting: true), (Written: returning, Accepting: false) }
            .Where(f => f.Written is not null)
            .Select(f =>
            {
                var (type, scope) = TypeWritten(f.Written!, env);
                return (Type: ReadType(type, scope), f.Accepting);
            })
            .ToList();
        var carried = written is null ? null : KeyWritten(written, env);

        var options = ReadOptions(asked, env, "names", Kinds);
        var names = NamesIn(env);
        // A union's name is not bound to anything, but (:meta ...) can be said of it.
        if (carried is not null)
        {
            var listed = names.Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
            names = names.Concat(_unionTypes.Keys
                .Where(n => !listed.Contains(n) && IsUnionName(n, env)).Select(n => (n, "type-alias")));
        }

        var found = names
            .Where(n => carried is null || NamedMeta(n.Name, env)?.Has(carried) == true)
            .Where(n => !IsRemovedName(n.Name))
            .Where(n => options.Flags.Count == 0 || options.Flags.Contains(n.Kind))
            // A record's name is its constructor's too, which is what takes and gives types.
            .Where(n => filters.Count == 0 || n.Kind is not "record-type")
            .Select(n => (n.Name, n.Kind,
                Far: filters.Select(f => DistanceOf(n.Name, env, f.Type, f.Accepting)).ToList()))
            .Where(n => n.Far.All(d => d is not null))
            // A record type and its constructor share a name, and the type is listed first.
            .OrderBy(n => n.Far.Sum(d => d ?? 0))
            .ThenBy(n => n.Name, StringComparer.Ordinal)
            .ThenBy(n => n.Kind is "record-type" ? 0 : 1)
            .Select(n => new RecordValue(_nameType, [new Symbol(n.Name), new KeywordValue(n.Kind)]));
        return new List(options.Apply(found, n => n.Values[0].ToSyntax()));
    }

    // The options of names without those that take a value, and the values.
    internal static (List Options, SExprBase? Meta, SExprBase? Accepting, SExprBase? Returning) SplitNamesOptions(List written)
    {
        var (first, meta) = SplitOption(written, "meta", "names");
        var (second, accepting) = SplitOption(first, "accepting", "names");
        var (options, returning) = SplitOption(second, "returning", "names");
        return (options, meta, accepting, returning);
    }

    // A name that has had another take its place is not listed or suggested, unless a program has given it a meaning
    // of its own.
    internal bool IsRemovedName(string name) => OldForms.IsOldHead(name) && !TakenInSession(name);

    /// <summary>What a name at the top level is bound to, if it is bound.</summary>
    internal bool TryGlobalValue(string name, out SExprBase value) => (_replScope ?? _global).TryLookup(name, out value);

    /// <summary>A type name with the top level's aliases expanded.</summary>
    internal string ExpandGlobalAliases(string type) => ExpandAliases(type, _global);

    /// <summary>The names that can be used at the top level.</summary>
    // Helpers, whose names start with %, are not listed but can be called, so a program that calls one is not wrong.
    internal IEnumerable<string> GlobalNames() => NamesIn(_replScope ?? _global).Select(n => n.Name)
        .Concat((_replScope ?? _global).Bindings().Select(b => b.Name).Where(n => n.StartsWith('%')));

    /// <summary>The record types and the names that stand for .NET types at the top level, with the kind of each.</summary>
    internal IEnumerable<(string Name, string Kind)> TypeNamesInScope() => NamesIn(_replScope ?? _global)
        .Where(n => n.Kind is "record-type" or "type-alias")
        .Select(n => (n.Name, n.Kind == "type-alias" ? "class" : n.Kind));

    /// <summary>The forms this evaluator has, which editing help goes by.</summary>
    internal FormRegistry Forms => _forms;

    /// <summary>The forms, with the shapes of the macros that the session has, for editing help.</summary>
    internal FormRegistry EditingForms => _forms.WithMacros(ShapeInSession, TakenInSession);

    // Whether the session has given a name to something of its own, whatever the library has by it.
    internal bool TakenInSession(string name) =>
        TryGlobalValue(name, out var value)
        && !(_core.TryLookup(name, out var library) && ReferenceEquals(library, value));

    // Whether a name means something of a program's where code is written, rather than what the language has by it.
    internal bool HidesBuiltIn(string name, Environment env) =>
        env.TryLookup(name, out var value)
        && !(_core.TryLookup(name, out var library) && ReferenceEquals(library, value));

    // What a macro of the session declares. Those of the library are known without asking.
    private SpecialForm? ShapeInSession(string name) =>
        TryGlobalValue(name, out var value) && value is MacroValue macro && macro.Environment != _core && macro.Shape is { } shape
            ? shape
            : null;

    /// <summary>
    /// The special form that a name means at the top level; null if this evaluator has none by it, or the program has
    /// given the name to something of its own.
    /// </summary>
    internal SpecialForm? FormOf(string name) => Meaning(new Symbol(name), _replScope ?? _global);

    internal SpecialForm? FormOf(Symbol head) => _forms.Find(head);

    /// <summary>What a name at the top level is, and how it is written if it is called; null if it is not bound.</summary>
    internal (string Kind, string? Signature)? Describe(string name)
    {
        if (FormOf(name) is not null) return ("special-form", null);
        // Looked up as written, so that lisp/name is the language's own whatever the program has defined.
        if (!TryLookupNamed(name, _replScope ?? _global, out var value)) return null;
        name = Unprefixed(name);
        if (value is MacroValue macro) return ("macro", MacroText(name, macro));
        return (NameKindOf(value), SignatureOfValue(name, value)?.ToString());
    }

    // What Describe gives as the kind, without building a signature.
    internal string? KindOf(string name) => FormOf(name) is not null ? "special-form"
        : TryLookupNamed(name, _replScope ?? _global, out var value) ? NameKindOf(value)
        : null;

    /// <summary>
    /// How a form, macro or function at the top level is called, a signature for each way; none if it cannot be called or
    /// is not bound.
    /// </summary>
    internal IReadOnlyList<CallSignature> SignaturesOf(string name)
    {
        var doc = DocOf(name);
        if (FormOf(name) is { } form)
            return [.. form.Signatures.Select(s => LibraryTypes.Apply(Unprefixed(name), s) with { Doc = doc })];
        if (!TryLookupNamed(name, _replScope ?? _global, out var value)) return [];
        name = Unprefixed(name);
        IEnumerable<CallSignature> ways = value is MacroValue macro
            ? CallSignature.ReadAll(MacroText(name, macro))
                .Select(way => IsLibrarys(name, value) ? LibraryTypes.Apply(name, way) : way)
                .Select(way => way.Returning(macro.Returns?.Type))
            : SignatureOfValue(name, value) is { } function
                ? [LibraryNameOf(name, value) is { } own ? LibraryTypes.Apply(own, function) with { CanDeclareResult = false }
                    : value is BuiltinFunction { Async: null } ? function with { IsFunction = false } : function]
                : [];
        var definedAt = value is ClosureValue closure ? closure.DefinedAt
            : value is GenericFunction generic ? generic.DefinedAt : default;
        return [.. ways.Select(s => (value is ClosureValue untyped
            ? s.WorkedBy(() => new Checker(() => this, session: untyped.Environment).ResultShown(name, untyped))
            : s) with { Doc = doc, DefinedAt = definedAt })];
    }

    // Whether a value is what the language itself has by a name.
    internal bool IsLibrarys(string name, SExprBase value) =>
        _core.TryLookup(name, out var library) && ReferenceEquals(library, value);

    // The name that LibraryTypes has a value under, or null if it is not the language's own.
    internal string? LibraryNameOf(string name, SExprBase value) =>
        IsLibrarys(name, value) ? name
        : value is ClosureValue { Name: { } own, Environment.ModuleName: { } module } && Libraries.IsReserved(module)
            ? $"{module}/{own}"
            : null;

    // Whether the session has made a name its own, so that what is known of the language's by it does not apply.
    internal bool SessionHasOwn(string name) =>
        TryLookupNamed(name, _replScope ?? _global, out var value) && !IsLibrarys(Unprefixed(name), value) && value switch
        {
            ClosureValue { Environment.ModuleName: { } module } => !Libraries.IsReserved(module),
            MacroValue { Environment.ModuleName: { } module } => !Libraries.IsReserved(module),
            _ => true
        };

    // How a function is called, or null for a value that does not say.
    private static CallSignature? SignatureOfValue(string name, SExprBase value) => value switch
    {
        ClosureValue closure => Ruled(Described(CallSignature.Of(name, closure.Written()), closure), closure),
        BuiltinFunction { Signature: { } declared } => declared with { Name = name, IsFunction = true },
        BuiltinFunction { Async: { } async } =>
            Ruled(Described(CallSignature.Of(name, async.Written()), async), async) with { IsAwaited = true },
        GenericFunction { Parameters: { } written } =>
            CallSignature.Of(name, written.Select(p => p is List { Count: 2 } typed ? typed[0].ToSyntax() : p.ToSyntax())),
        _ => null
    };

    private static CallSignature Ruled(CallSignature signature, ClosureValue closure) =>
        closure.Rules is { } rules ? signature with { Rules = rules } : signature;

    // What is written of a set leaves out what is said of each value, which its declared type still has.
    private static CallSignature Described(CallSignature signature, ClosureValue closure)
    {
        signature = signature.Returning(closure.Returns?.Type) with { CanDeclareResult = closure.Returns is null, IsFunction = true };
        if (closure.Types is not { } types) return signature;
        var sets = types.Each.OfType<DeclaredParameter>().Where(d => d.Type is ValuesType or UnionType)
            .ToDictionary(d => d.Name, d => d.Type);
        return sets.Count == 0 ? signature
            : signature.With(signature.AsWritten.Select(p => sets.TryGetValue(p.Name, out var type) ? p with { Type = type } : p));
    }

    private string MacroText(string name, MacroValue macro) =>
        macro.Shape is { } shape ? MacroShape.Named(shape, name).Signature : MacroSignature(name, macro);

    // How a macro that declares no shape is written: as the language says for its own, and else by its parameters.
    private string MacroSignature(string name, MacroValue macro) =>
        !TakenInSession(name) && WrittenSignatures.TryGetValue(name, out var written) ? written
            : $"({string.Join(' ', macro.Parameters.Select((p, i) => macro.Types?.Each[i] is { } declared
                    ? TypeSyntax.Annotate(BindingList.SuggestedPattern(p), null, declared.InSignature)
                    : BindingList.SuggestedPattern(p)).Prepend(name))})";

    /// <summary>How a name at the top level is written if it is called, or else what kind it is; null if not bound.</summary>
    internal string? Brief(string name) => Describe(name) is var (kind, signature)
        ? signature ?? FormOf(name)?.Signature ?? kind.Replace('-', ' ')
        : null;

    /// <summary>The doc of a name at the top level, or null if it has none or is not bound.</summary>
    public string? DocOf(string name)
    {
        if (FormOf(name) is { } form) return form.Doc;
        var scope = _replScope ?? _global;
        if (!TryLookupNamed(name, scope, out var value)) return null;
        return (value switch
        {
            ClosureValue closure => closure.Doc,
            MacroValue macro => macro.Doc,
            BuiltinFunction builtin => builtin.Doc ?? builtin.Async?.Doc,
            GenericFunction generic => generic.Doc,
            ProtocolValue protocol => protocol.Doc,
            _ => null
        }) ?? MetaDocOf(name, scope);
    }

    private IEnumerable<(string Name, string Kind)> NamesIn(Environment env) =>
    [
        .. _forms.Names.Select(n => (n, "special-form")),
        .. BuiltinType.Names.Select(n => (n, "built-in-type")),
        .. env.TypeNames().Select(n => (n, "record-type")),
        .. env.AliasNames().Select(n => (n, "type-alias")),
        // A name that starts with % is a helper of the language's own code, so it is not listed.
        .. env.Bindings().Where(b => !b.Name.StartsWith('%')).Select(b => (b.Name, NameKindOf(b.Value)))
    ];

    private static string NameKindOf(SExprBase value) => value switch
    {
        GenericFunction => "generic",
        MacroValue => "macro",
        ProtocolValue => "protocol",
        BuiltinFunction or ClosureValue => "function",
        _ => "value"
    };

    // Such as #<record-type point>.
    private static string PrintName(RecordValue name) =>
        $"#<{((KeywordValue)name.Values[1]).Name} {name.Values[0].ToSyntax()}>";
}
