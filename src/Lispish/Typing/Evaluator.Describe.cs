using System.Reflection;

namespace Lispish;

// What doc and signature say of types, metadata keys and .NET methods, and of where a definition is.
public sealed partial class Evaluator
{
    // The doc and the place of each enum that defenum has made, by the .NET type's name.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string? Doc, SourcePosition At)> _enumSites = new();

    // What a name is bound to, where alias/name is what a required module exports.
    private bool TryLookupNamed(string name, Environment scope, out SExprBase value)
    {
        if (scope.TryLookup(name, out value)) return true;
        return name.IndexOf('/') is var slash and > 0 && scope.TryLookupModuleAlias(name[..slash], out var module)
            && module.Exports.ContainsKey(name[(slash + 1)..]) && module.Scope.TryLookup(name[(slash + 1)..], out value);
    }

    // What doc prints of a type, a metadata key or a .NET method; null for anything else.
    private string? DescribeTypeOrKey(string name, Environment env)
    {
        if (name.IndexOf('/') is var slash and > 0 && env.TryLookupModuleAlias(name[..slash], out var module))
            return DescribeTypeOrKey(name[(slash + 1)..], module.Scope);
        var bound = env.TryLookup(name, out var value);
        if (bound && value is TypeAliasValue alias)
            return Lines($"type {alias.Name}", alias.Type.WorkedOut, alias.Doc, MetaLine(name, env), PlaceLine(alias.DefinedAt));
        if (bound && value is MetaKey key) return DescribeKey(key);
        if (!bound && BuiltInMetaKeys.TryGetValue(name, out var builtIn)) return DescribeKey(builtIn);
        if (env.TryLookupType(name, out var record))
            return Lines(SignatureOfRecord(record),
                $"A record with {(record.Fields.Length == 0 ? "no fields" : "the fields " + Suggest.Join(FieldsOf(record)))}.",
                record.Doc, MetaLine(name, env), PlaceLine(record.DefinedAt));
        if (IsUnionName(name, env) && FindUnion(name, env) is { } union)
            return Lines($"union {name}",
                "Cases: " + string.Join(", ", union.Cases.Select(c => $"({string.Join(' ', FieldsOf(c).Prepend(c.Name))})")) + ".",
                MetaLine(name, env), PlaceLine(union.Cases[0].DefinedAt));
        if (env.TryLookupAlias(name, out var full) && DotNet.TryFindType(full, out var type))
        {
            if (!_enumSites.TryGetValue(full, out var site)) return DescribeDotNet(type);
            var values = ValuesOf(new Symbol(name), env) ?? [];
            return Lines($"enum {name}", site.Doc,
                "Values: " + string.Join(", ", values.Select(v => v.Value.ToSyntax() + (v.Description is { } said ? $" ({said})" : ""))) + ".",
                MetaLine(name, env), PlaceLine(site.At));
        }

        if (bound) return null;
        if (BuiltInType.All.ContainsKey(name)) return Lines($"built-in type {name}", TypeHelp.DocOf(name));
        return name.Contains('.') && DotNet.TryFindType(name, out var dotNet) ? DescribeDotNet(dotNet) : null;
    }

    private static string DescribeDotNet(Type type) => Lines($"{TypesForm.KindOf(type)} {DotNet.NameOf(type)}",
        $"(reflect {DotNet.NameOf(type)}) lists its members.");

    private static string DescribeKey(MetaKey key) => Lines(
        $"metadata key ({string.Join(' ', ParametersOfKey(key).Prepend(key.Name))})",
        $"Goes on {Suggest.Join([.. key.Targets.Select(t => ":" + t)])}.{(key.Repeats ? " It can be written twice." : "")}",
        key.Doc, PlaceLine(key.Shape.DefinedAt));

    private static IEnumerable<string> ParametersOfKey(MetaKey key) => key.Shape.Parameters.Select((p, i) =>
        key.Shape.Types?.Each[i] is { } declared ? $"({p} {declared.Written})" : p);

    private static string[] FieldsOf(RecordType record) =>
    [
        .. record.Fields.Select((field, i) => record.Types.ElementAtOrDefault(i) is { } declared ? $"{field} {declared.Written}" : field)
    ];

    private static string SignatureOfRecord(RecordType record) => $"({string.Join(' ', record.Fields.Prepend(record.Name))})";

    private static string Lines(params string?[] lines) => string.Join('\n', lines.Where(l => !string.IsNullOrEmpty(l)));

    // Code that was typed or given, and not read from a file, has no place worth saying.
    private static string? PlaceLine(SourcePosition at) =>
        at.IsKnown && at.File is { Length: > 0 } file ? $"Defined at {file}:{at.Line}:{at.Column}" : null;

    // What (meta name) gives, but for the doc, which is printed on its own.
    private string? MetaLine(string name, Environment env)
    {
        if (NamedMeta(name, env) is not { } set) return null;
        var said = set.Entries.Select(e => e.Key).Distinct().Where(k => k.Name != "doc")
            .Select(k => $":{k.Name} {set.Of(k).ToSyntax()}").ToList();
        return said.Count == 0 ? null : $"Metadata: {string.Join(", ", said)}";
    }

    // The signatures of a name, with what a record's constructor takes and gives.
    internal IReadOnlyList<CallSignature> TypedSignaturesOf(string name, Environment env)
    {
        var bound = TryLookupNamed(name, env, out var value);
        var ways = bound && name.Contains('/') && !env.TryLookup(name, out _) && SignatureOfValue(name, value) is { } own
            ? [own with { Doc = value is ClosureValue c ? c.Doc : null, DefinedAt = value is ClosureValue d ? d.DefinedAt : default }]
            : SignaturesOf(name);
        if (!bound || value is not BuiltinFunction { Makes: { } record }) return ways;
        return
        [
            .. ways.Select(way => way.With(way.AsWritten.Select((p, i) =>
                record.Types.ElementAtOrDefault(i) is { } declared ? p with { Type = declared.Type } : p)) with
            {
                Result = new DeclaredType(record.Name, record, null), Knowledge = Knowledge.CheckedAtRunTime
            })
        ];
    }

    // How each overload of a .NET method is called. Type:member, where the type can be written by an import.
    private IReadOnlyList<CallSignature> DotNetSignatures(string typeName, string member, Environment env)
    {
        if (!DotNet.TryFindType(ExpandAliases(typeName, env), out var type)) return [];
        var written = $"{typeName}:{member}";
        var walk = new EffectWalk(this, Declarations());
        walk.Code(new Symbol(member) { Package = typeName }, env, new(), written);
        var effect = walk.Found.Effect;
        return
        [
            .. type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.FlattenHierarchy)
                .Where(m => m.Name == member && !m.IsSpecialName)
                .Select(m => new CallSignature(written, m.GetParameters().Select(p =>
                    (Parameter)(p.Name ?? "x") with { Type = new NamedType(DotNet.NameOf(p.ParameterType)) }))
                {
                    Result = new NamedType(DotNet.NameOf(m.ReturnType)), Effect = effect, Knowledge = Knowledge.Known
                })
                .DistinctBy(s => string.Join(' ', s.Parameters.Select(p => p.Type!.ToString())))
        ];
    }

    private static string DotNetText(CallSignature way) =>
        $"({string.Join(' ', way.Parameters.Select(p => $"({p.Name} {p.Type})").Prepend(way.Name))}) -> {way.Result}";

    // The name of the type that a value which types gave stands for, or null for any other value.
    private Symbol? NameOfTypeValue(SExprBase value, Environment env)
    {
        if (value is not RecordValue { Type: var type } record || type != LanguageType("dotnet-type")) return null;
        var name = record.Values[0].ToSyntax();
        var known = record.Values[1] is NilValue || env.TryLookupAlias(name, out _) || env.TryLookupType(name, out _)
            || BuiltInType.All.ContainsKey(name);
        return new Symbol(known ? name : $"{record.Values[1].ToSyntax()}.{name}") { Position = record.Position };
    }

    // The type that code stands for where it gives a type as a value, such as (first (types :enum)); else the code.
    internal SExprBase TypeWritten(SExprBase written, Environment env)
    {
        switch (written)
        {
            case Symbol symbol when env.TryLookup(symbol.Name, out var held):
                return NameOfTypeValue(held, env) ?? written;
            case List { IsEmpty: false, First: Symbol head } when !TypeHelp.Operators.ContainsKey(head.Name)
                && env.TryLookup(head.Name, out var called) && called is ClosureValue or BuiltinFunction or GenericFunction:
                return NameOfTypeValue(Eval(written, env), env) is { } named ? named with { Position = written.Position } : written;
            default:
                return written;
        }
    }
}
