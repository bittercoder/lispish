using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    // (signature name) is the record that completion, help and errors read, as data.
    private void DefineSignatures() => DefineBuiltin("%signature", args =>
    {
        var name = args is [Symbol or StringValue]
            ? args[0] is Symbol symbol ? symbol.Name : ((StringValue)args[0]).Value
            : throw EvalException.Misused("signature expects (signature name)");
        if (FormOf(name) is null && !(_replScope ?? _global).TryLookup(name, out _))
            throw new EvalException($"signature: {name} is not defined", default);
        return new List([.. SignaturesOf(name).Select(Data)]);
    }, signature: ["name"]);

    private static SExprBase Data(CallSignature signature) => Entries(
        ("name", new StringValue(signature.Name)),
        ("doc", Text(signature.Doc)),
        ("type-variables", new List([.. signature.TypeVariables.Select(v => new StringValue(v))])),
        ("parameters", new List([.. signature.Parameters.Select(Data)])),
        ("result", Text(signature.Result?.ToString())),
        ("effect", Word(signature.Effect.ToString())),
        ("knowledge", Word(signature.Knowledge == Knowledge.CheckedAtRunTime ? "checked" : signature.Knowledge.ToString())),
        ("reason", Text(signature.UnknownBecause)));

    private static SExprBase Data(Parameter parameter) => Entries(
        ("name", new StringValue(parameter.Name)),
        ("kind", Word(parameter.Kind.ToString())),
        ("type", Text(parameter.Type?.ToString())),
        ("default", Text(parameter.Default)),
        ("doc", Text(parameter.Doc)));

    private static SExprBase Entries(params (string Key, SExprBase Value)[] entries) => new MapValue(
        entries.ToImmutableDictionary(e => (SExprBase)new KeywordValue(e.Key), e => e.Value));

    private static SExprBase Text(string? text) => text is null ? NilValue.Instance : new StringValue(text);

    private static KeywordValue Word(string name) => new(name.ToLowerInvariant());
}
