using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    private void DefineProtocols()
    {
        _sequenceProtocol = new ProtocolValue("seq", [_empty, _first, _rest])
        {
            Doc = "What a sequence is: it has empty?, first and rest. A list, a vector, a string and a lazy sequence are, and so is a type of yours that has methods for all three."
        };
        _core.Define("seq", _sequenceProtocol);

        DefineBuiltin("satisfies?", args =>
        {
            if (args.Count != 2) throw EvalException.Misused("satisfies? takes exactly two arguments");
            return args[0] is ProtocolValue protocol
                ? Boolean(Satisfies(protocol, args[1]))
                : throw EvalException.Blaming($"satisfies?: expected a protocol, got {args[0].ToSyntax()}",
                    new Blame(0, "satisfies?", "Protocol", args[0]));
        }, signature: ["protocol", "x"], doc: "True if x can be used where protocol is expected. A sequence is one if it is nil or something cons and rest accept.");
    }

    private bool Satisfies(ProtocolValue protocol, SExprBase value)
    {
        // Having the methods is not enough to be a sequence, so this asks what cons and the rest would accept.
        if (protocol == _sequenceProtocol) return value is NilValue || Sequences.IsSequence(value);

        var type = BuiltinType.Of(value);
        return protocol.Functions.All(function => function.HasMethodFor(type));
    }

    // What can be told of a defprotocol without running it: its name, and how each signature is written.
    internal static void CheckProtocol(List form, Environment env)
    {
        ProtocolName(form, env);
        foreach (var signature in Signatures(form)) ReadSignature(signature);
    }

    // A string after the name says what the protocol is for.
    private static List Signatures(List form) =>
        form.Count > 2 && form[2] is StringValue ? form.Rest.Rest.Rest : form.Rest.Rest;

    // (function [parameter...] ["doc"])
    private static (Symbol Function, List Parameters, string? Doc) ReadSignature(SExprBase signature)
    {
        if (signature is not List { Count: 2 or 3 } pair
            || pair.Count == 3 && pair[2] is not StringValue
            || pair[0] is not Symbol { Package: null } function || BindingList.Of(pair[1], "defprotocol") is not { } parameters)
            throw Misshapen($"defprotocol: expected (function [parameter...]), got {signature.ToSyntax()}",
                signature, "this is not a function of the protocol",
                "Write each function as its name and its parameters, as in (show [x]).");
        return (function, parameters, (pair.Count == 3 ? (StringValue)pair[2] : null)?.Value);
    }

    private static Symbol ProtocolName(List form, Environment env)
    {
        if (form.Count < 2)
            throw Misshapen("defprotocol expects (defprotocol name (function [parameter...])...)", form);
        if (form[1] is not Symbol { Package: null } name)
            throw new EvalException(
                $"defprotocol: expected a symbol to name the protocol, got {form[1].ToSyntax()}", form[1].Position);

        RequireBindable(name, env);
        return name;
    }

    // (defprotocol name (function (parameter...))...) declares a generic function for each signature.
    internal static Symbol EvalDefprotocol(List form, Environment env)
    {
        var name = ProtocolName(form, env);

        // Every signature is checked before anything is defined. A string after the name says what the protocol is
        // for, and one after a signature what its function does.
        var protocolDoc = form.Count > 2 && form[2] is StringValue text ? text.Value : null;
        var signatures = Signatures(form);
        var functions = ImmutableArray.CreateBuilder<GenericFunction>(signatures.Count);
        foreach (var signature in signatures)
        {
            var (function, parameters, doc) = ReadSignature(signature);
            if (parameters.IsEmpty)
                throw new EvalException(
                    $"defprotocol: {function.Name} needs at least one parameter", signature.Position);
            RequireBindable(function, env);
            RequireParameterNames(parameters, "defprotocol", env);
            if (function.Name == name.Name)
                throw new EvalException(
                    $"defprotocol: a function cannot have the same name as the protocol: {name.Name}",
                    function.Position);
            if (functions.Any(f => f.Name == function.Name))
                throw new EvalException($"defprotocol: duplicate function: {function.Name}", function.Position);
            if (env.TryLookup(function.Name, out var existing) && existing is GenericFunction)
                throw new EvalException(
                    $"defprotocol: {function.Name} is already a generic function", function.Position);
            functions.Add(new GenericFunction(function.Name, parameters.Count)
                { Parameters = parameters, DefinedAt = parameters.Position, ProtocolName = name.Name, Doc = doc });
        }

        var protocol = new ProtocolValue(name.Name, functions.MoveToImmutable()) { Doc = protocolDoc };
        foreach (var function in protocol.Functions) env.Define(function.Name, function);
        env.Define(name.Name, protocol);
        return name;
    }

    internal static void RequireExtendParts(List form)
    {
        if (form.Count < 3)
            throw Misshapen("extend expects (extend type protocol (function [parameter...] body...)...)", form);
    }

    // (extend type protocol (function [parameter...] body...)...) adds a method to every function of the protocol,
    // specialised on the first parameter. Nothing is added unless all of them are right.
    internal SExprBase EvalExtend(List form, Environment env)
    {
        RequireExtendParts(form);

        var type = LookupType(form[1], env, "extend");
        if (Eval(form[2], env) is not ProtocolValue protocol)
            throw new EvalException(
                $"extend: expected a protocol, got {form[2].ToSyntax()}", form[2].Position);

        var methods = new Dictionary<GenericFunction, Method>();
        foreach (var clause in form.Rest.Rest.Rest)
        {
            if (clause is not List { Count: >= 3 } method
                || method[0] is not Symbol { Package: null } name || BindingList.Of(method[1], "extend") is not { } parameters)
                throw Misshapen($"extend: expected (function [parameter...] body...), got {clause.ToSyntax()}",
                    clause, "this does not implement a function",
                    "Write each one as its name, its parameters and a body, as in (show [x] x).");

            var function = protocol.Functions.FirstOrDefault(f => f.Name == name.Name)
                ?? throw new EvalException(
                    $"extend: {name.Name} is not a function of protocol {protocol.Name}", name.Position);
            if (methods.ContainsKey(function))
                throw new EvalException($"extend: duplicate function: {name.Name}", name.Position);
            RejectRestMarker(parameters, "extend");
            RequireArity(function, parameters, "extend");
            var names = RequireParameterNames(parameters, "extend", env);

            var specialisers = new LispType?[names.Length];
            specialisers[0] = type;
            var body = new ClosureValue(function.Name, names, [..method.Rest.Rest], env);
            methods.Add(function, new Method([..specialisers], body, method.Position));
        }

        var missing = protocol.Functions.Where(f => !methods.ContainsKey(f)).Select(f => f.Name).ToList();
        if (missing.Count > 0)
            throw new EvalException(
                $"extend: {type.Name} is missing {string.Join(", ", missing)} from protocol {protocol.Name}",
                form.Position);

        foreach (var function in protocol.Functions)
            RequireReplaceable(function, methods[function].Specialisers, "extend", methods[function].Position);
        if (protocol == _sequenceProtocol && type is not RecordType)
            throw new EvalException(
                $"extend: only records can be made sequences, not {type.Name}", form[1].Position);

        foreach (var (function, method) in methods) function.Add(method);
        return form[1];
    }

    private static EvalException Misshapen(string message, SExprBase wrong, string label, string hint) =>
        new(message, wrong.Position)
        {
            Explain = _ => new Diagnostic("Wrong part") { Primary = new Label(default, label), Hint = hint }
        };
}
