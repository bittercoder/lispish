using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    // (signature name) is the record that completion, help and errors read, as data.
    private void DefineSignatures() => DefineBuiltin("%signature", args =>
    {
        var scope = _replScope ?? _global;
        if (TypeNamedByValue(args[0], scope) is var (typed, home)) (args, scope) = ([typed], home);
        if (args[0] is Symbol { Package: { } package } method)
        {
            var overloads = DotNetSignatures(package, method.Name, scope);
            if (overloads.Count > 0) return new List([.. overloads.Select(Data)]);
            throw NothingCalled($"{package}:{method.Name}",
                DescribeMember(package, method.Name, scope) is null
                    ? $"{package} has no method {method.Name}"
                    : $"{method.Name} is not a method, so it has no signature",
                "Check how it is spelled; (reflect " + package + ") lists its members.");
        }

        var name = args[0] is Symbol symbol ? symbol.Name
            : args[0] is StringValue text ? text.Value
            : throw NotA(0, "signature", "a name, such as map", args[0]);
        var bound = TryLookupNamed(name, scope, out var value);
        if (FormOf(name) is null && !bound)
            throw NothingCalled(name, $"nothing is called {name} here",
                $"Define {name} before asking for its signature, or check how it is spelled.");
        var effect = FormOf(name) is null && value is ClosureValue or BuiltinFunction or GenericFunction
            ? EffectsOf(value!, name, scope).Effect
            : Effect.Unknown;
        return new List([.. TypedSignaturesOf(name, scope).Select(s => Data(s with { Effect = effect }))]);

        static EvalException NothingCalled(string name, string label, string hint) =>
            new($"signature: {name} is not defined", default)
            {
                Explain = _ => new Diagnostic("Unknown name") { Primary = new Label(default, label), Hint = hint }
            };
    }, signature: ["name"]);

    private static SExprBase Data(CallSignature signature) => Entries(
        ("name", new StringValue(signature.Name)),
        ("doc", Text(signature.Doc)),
        ("type-variables", new List([.. signature.TypeVariables.Select(v => new StringValue(v))])),
        ("parameters", new List([.. signature.Parameters.Select(Data)])),
        ("rules", new List([.. signature.Rules.Select(r => new StringValue(r.ToString()))])),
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
