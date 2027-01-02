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

    // Whether every value of the .NET type satisfies the protocol, as far as the type says.
    private bool SatisfiedBy(ProtocolValue protocol, Type type) =>
        protocol == _sequenceProtocol
            ? typeof(System.Collections.IEnumerable).IsAssignableFrom(type)
            : protocol.Functions.All(function => function.HasMethodFor(BuiltinType.OfDotNet(type)));

    // What can be told of a defprotocol without running it: its name, and how each signature is written.
    internal static void CheckProtocol(List form, Environment env)
    {
        ProtocolName(form, env);
        foreach (var signature in Signatures(form))
        {
            var read = ReadSignature(signature);
            RequireApart((Symbol)form[1], read.Function, read.Parameters, signature);
            foreach (var type in read.Types ?? [])
                if (type is not null) TypeSyntax.Read(type);
            if (read.Returns is not null) TypeSyntax.Read(read.Returns);
        }
    }

    // A string after the name says what the protocol is for.
    private static List Signatures(List form) =>
        form.Count > 2 && form[2] is StringValue ? form.Rest.Rest.Rest : form.Rest.Rest;

    // (function [parameter...] "doc"? :returns type?), where a parameter after the first may be (name :type T).
    internal static (Symbol Function, List Parameters, SExprBase?[]? Types, SExprBase? Returns, string? Doc) ReadSignature(
        SExprBase signature)
    {
        var items = signature is List list ? list.ToArray() : [];
        var at = 2;
        var doc = items.Length > at && items[at] is StringValue said ? said.Value : null;
        if (doc is not null) at++;
        SExprBase? returns = null;
        if (items.Length > at && items[at] is KeywordValue { Name: "returns" } marker)
        {
            if (items.Length == at + 1)
                throw Misshapen($"defprotocol: no type follows :returns, in {signature.ToSyntax()}", marker,
                    "no type follows this", "Write the type after it, as in (show [x] :returns String).");
            returns = items[at + 1];
            if (returns is List { IsEmpty: false, First: Symbol { Name: MatchArg.Word } })
                throw Misshapen($"defprotocol: :returns takes no {MatchArg.Word}, in {signature.ToSyntax()}", returns,
                    "a protocol's result does not depend on its arguments",
                    "Write the types that it may be with or, as in :returns (or String Integer).");
            at += 2;
        }

        if (items.Length < 2 || items.Length != at
            || items[0] is not Symbol { Package: null } function || BindingList.Of(items[1], "defprotocol") is not { } written)
            throw Misshapen($"defprotocol: expected (function [parameter...]), got {signature.ToSyntax()}",
                signature, "this is not a function of the protocol",
                "Write each function as its name and its parameters, as in (show [x]).");
        if (MisplacedReturns(written) is { } misplaced) throw misplaced;
        foreach (var parameter in written) RefuseAdmission(parameter, "a protocol's signature");
        var (parameters, types) = SplitTypes(written);
        if (types is [{ } receiver, ..])
            throw Misshapen($"defprotocol: the first parameter of {function.Name} takes no type", receiver,
                "this is the value that chooses the method",
                "Leave its type out, as in (show [x (indent :type Integer)]): extend says which types it has.");
        return (function, parameters, types, returns, doc);
    }

    private static void RequireApart(Symbol protocol, Symbol function, List parameters, SExprBase signature)
    {
        if (parameters.IsEmpty)
            throw new EvalException(
                $"defprotocol: {function.Name} needs at least one parameter", signature.Position);
        if (function.Name == protocol.Name)
            throw Misshapen($"defprotocol: a function cannot have the same name as the protocol: {protocol.Name}",
                function, "this is the protocol's name too",
                "Name the function for what it does, as in (defprotocol Shown (show [x])).");
    }

    // The type that a protocol's name stands for: whatever satisfies? says is one. The protocol is asked for as a value is
    // judged, as a signature may name the one that it is part of before it is made.
    private DeclaredProtocol ProtocolType(string written, string name, Func<ProtocolValue> protocol) => new(written, name,
        new BuiltinFunction(name, (args, _) => Boolean(Satisfies(protocol(), args[0]))));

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
    internal Symbol EvalDefprotocol(List form, Environment env)
    {
        var name = ProtocolName(form, env);

        // Every signature is checked before anything is defined. A string after the name says what the protocol is
        // for, and one after a signature what its function does.
        var protocolDoc = form.Count > 2 && form[2] is StringValue text ? text.Value : null;
        var signatures = Signatures(form);
        var functions = ImmutableArray.CreateBuilder<GenericFunction>(signatures.Count);
        // A signature may name the protocol that it is part of, which is not made yet.
        ProtocolValue? made = null;
        var own = ProtocolType(name.Name, name.Name, () => made!);
        TypeExpr Named(Symbol symbol) => symbol.Name == name.Name ? own : TypeNamedBy(symbol, env);
        foreach (var signature in signatures)
        {
            var (function, parameters, types, returns, doc) = ReadSignature(signature);
            RequireApart(name, function, parameters, signature);
            RequireBindable(function, env);
            RequireParameterNames(parameters, "defprotocol", env);
            if (functions.Any(f => f.Name == function.Name))
                throw new EvalException($"defprotocol: duplicate function: {function.Name}", function.Position);
            if (env.TryLookup(function.Name, out var existing) && existing is GenericFunction)
                throw new EvalException(
                    $"defprotocol: {function.Name} is already a generic function", function.Position);
            DeclaredParameter Declared(string parameter, SExprBase type, SExprBase whole) => Declare(parameter, type,
                TypeSyntax.Read(type, Named, keyword => ConstraintNamedBy(keyword, env)), whole) with { Protocol = name.Name };
            var declared = types is null && returns is null ? null : new ProtocolSignature(
                [.. parameters.Select((p, i) => types?[i] is { } type ? Declared(p.ToSyntax(), type, p) : null)],
                returns is null ? null : Declared(TheResult, returns, returns), env);
            functions.Add(new GenericFunction(function.Name, parameters.Count)
            {
                Parameters = parameters, DefinedAt = parameters.Position, ProtocolName = name.Name, Doc = doc,
                Signature = declared
            });
        }

        var protocol = made = new ProtocolValue(name.Name, functions.MoveToImmutable()) { Doc = protocolDoc };
        foreach (var function in protocol.Functions) env.Define(function.Name, function);
        env.Define(name.Name, protocol);
        _protocolTypes[name.Name] = true;
        return name;
    }

    // The names that defprotocol has made, for completion.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _protocolTypes = new();

    // The arguments of a call of a protocol's function, once each has been checked, which is a copy where any is converted.
    private SExprBase[] CheckArguments(GenericFunction generic, SExprBase[] args, List? call, SourcePosition at)
    {
        if (generic.Signature is not { } signature) return args;
        var bound = args;
        var fitted = FitFirst(null, generic.Name, signature.Each, args.Length, -1, args, signature.Scope, call,
            at);
        for (var i = 0; i < args.Length; i++)
        {
            if (signature.Each[i] is not { } declared) continue;
            var converted = AdmitArgument(generic.Name, declared, args, i, signature.Scope, call, at, fitted);
            if (ReferenceEquals(converted, args[i])) continue;
            if (ReferenceEquals(bound, args)) bound = [.. args];
            bound[i] = converted;
        }

        return bound;
    }

    internal static void RequireExtendParts(List form)
    {
        if (form.Count < 3)
            throw Misshapen("extend expects (extend type protocol (function [parameter...] body...)...)", form);
    }

    // Without running, what records there are is not known, so only a name that no record is likely to have is refused.
    internal static void RequireExtendType(List form)
    {
        RequireExtendParts(form);
        if (form[1] is Symbol { Package: null, Name: "String" or "Boolean" or "System.String" or "System.Int32"
                or "System.Int64" or "System.Double" or "System.Boolean" } type)
            RefuseExtendedType(type, "extend");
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
            // The protocol's function checks the arguments, by the types that the protocol declares.
            if (function.Signature is { } signature)
                body = body with
                {
                    Assigned = ClosureValue.Remembered(names.Length, at => signature.Each[at] is { } declared
                        ? (declared with { Name = names[at] }, signature.Scope)
                        : null)
                };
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
