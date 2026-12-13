namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>The names that are handled by the evaluator itself, rather than being bound to anything.</summary>
    public static IReadOnlyList<string> SpecialForms { get; } =
    [
        "quote", "quasiquote", "unquote", "unquote-splicing", "define", "defmacro", "macroexpand-1", "macroexpand",
        "macroexpand-all", "defrecord", "defexception", "defclass", "definterface", "reify",
        "base", "raise-event", "defgeneric", "defmethod", "defprotocol", "extend", "lambda", "async-lambda", "await",
        "reflect",
        "namespaces", "types", "names", "modules", "lazy-seq", "new", "dict", "hash-set", "set!", "add!", "remove!", "cast", "as", "try",
        "throw", "raise-error", "check-on-error", "using", "import", "require", "module", "if", "let", "cond", "and", "or", "do"
    ];

    private static readonly string[] Kinds =
        ["special-form", "macro", "function", "generic", "protocol", "record-type", "built-in-type", "type-alias", "value"];

    private RecordType _nameType = null!;

    private void DefineNames()
    {
        _nameType = new RecordType("lispish-name", ["name", "kind"], this) { Printer = PrintName };
        _global.DefineType(_nameType);
        DefineRecordPredicateAndAccessors(_nameType, _global);
    }

    // (names [:kind...] [option...]) lists what can be named where it is called.
    private List EvalNames(List list, Environment env)
    {
        var options = ReadOptions(list.Rest, env, "names", Kinds);
        var found = NamesIn(env)
            .Where(n => options.Flags.Count == 0 || options.Flags.Contains(n.Kind))
            // A record type and its constructor share a name, and the type is listed first.
            .OrderBy(n => n.Name, StringComparer.Ordinal)
            .ThenBy(n => n.Kind is "record-type" ? 0 : 1)
            .Select(n => new RecordValue(_nameType, [new Symbol(n.Name), new KeywordValue(n.Kind)]));
        return new List(options.Apply(found, n => n.Values[0].ToSyntax()));
    }

    /// <summary>A type name with the top level's aliases expanded.</summary>
    internal string ExpandGlobalAliases(string type) => ExpandAliases(type, _global);

    /// <summary>The names that can be used at the top level.</summary>
    internal IEnumerable<string> GlobalNames() => NamesIn(_replScope ?? _global).Select(n => n.Name);

    private static IEnumerable<(string Name, string Kind)> NamesIn(Environment env) =>
    [
        .. SpecialForms.Select(n => (n, "special-form")),
        .. BuiltinType.Names.Select(n => (n, "built-in-type")),
        .. env.TypeNames().Select(n => (n, "record-type")),
        .. env.AliasNames().Select(n => (n, "type-alias")),
        .. env.Bindings().Select(b => (b.Name, NameKindOf(b.Value)))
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
