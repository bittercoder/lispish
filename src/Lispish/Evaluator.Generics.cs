using System.Collections.Immutable;

namespace Lispish;

public sealed partial class Evaluator
{
    internal static (Symbol Name, List Parameters) ReadDefgeneric(List form, Environment env)
    {
        if (form.Count is not (3 or 4) || BindingList.Of(form[2], "defgeneric") is not { } parameters || form.Count == 4 && form[3] is not StringValue)
            throw Misshapen("defgeneric expects (defgeneric name [parameter...] [\"doc\"])", form);
        if (form[1] is not Symbol { Package: null } name)
            throw new EvalException(
                $"defgeneric: expected a symbol to name the function, got {form[1].ToSyntax()}", form[1].Position);

        RequireBindable(name, env);
        RequireParameterNames(parameters, "defgeneric", env);
        return (name, parameters);
    }

    // (defgeneric name (parameter...) ["doc"]) binds a generic function with no methods in the current scope.
    internal static Symbol EvalDefgeneric(List form, Environment env)
    {
        var (name, parameters) = ReadDefgeneric(form, env);
        env.Define(name.Name, new GenericFunction(name.Name, parameters.Count)
            { Parameters = parameters, DefinedAt = form.Position, Doc = form.Count == 4 ? ((StringValue)form[3]).Value : null });
        return name;
    }

    internal static (Symbol Name, List Parameters) ReadDefmethod(List form)
    {
        if (form.Count < 4 || BindingList.Of(form[2], "defmethod") is not { } parameters)
            throw Misshapen("defmethod expects (defmethod name [parameter...] body...)", form);
        if (form[1] is not Symbol { Package: null } name)
            throw new EvalException(
                $"defmethod: expected the name of a generic function, got {form[1].ToSyntax()}", form[1].Position);
        return (name, parameters);
    }

    // (defmethod name (parameter...) body...), where a parameter is a name, or (name type) to specialise it.
    internal Symbol EvalDefmethod(List form, Environment env)
    {
        var (name, parameters) = ReadDefmethod(form);
        if (!(name.Home ?? env).TryLookup(name.Name, out var value) || value is not GenericFunction generic)
            throw new EvalException(
                $"defmethod: {name.Name} is not a generic function; declare it with defgeneric", name.Position);
        RejectRestMarker(parameters, "defmethod");
        RequireArity(generic, parameters, "defmethod");

        var names = ImmutableArray.CreateBuilder<string>(parameters.Count);
        // A name such as Number stands for several kinds of value, and so for a method of each.
        var types = ImmutableArray.CreateBuilder<LispType?[]>(parameters.Count);
        var written = new System.Collections.Generic.List<Symbol?>();
        foreach (var parameter in parameters)
        {
            var (symbol, type) = parameter switch
            {
                Symbol { Package: null } plain => (plain, new LispType?[] { null }),
                List { Count: 2 } pair when pair[0] is Symbol { Package: null } first && pair[1] is Symbol or NilValue =>
                    (first, LookupTypes(pair[1], env, "defmethod")),
                _ => throw new EvalException(
                    $"defmethod: expected a parameter name or (name type), got {parameter.ToSyntax()}",
                    parameter.Position)
            };
            if (names.Contains(symbol.Name))
                throw new EvalException($"defmethod: duplicate parameter: {symbol.Name}", symbol.Position);
            RequireBindable(symbol, env);
            names.Add(symbol.Name);
            types.Add(type);
            written.Add(parameter is List specialised ? specialised[1] as Symbol : null);
        }

        var bound = names.MoveToImmutable();
        var body = new ClosureValue(generic.Name, bound, [..form.Rest.Rest.Rest], env)
        {
            Assigned = written.TrueForAll(w => w is null) ? null : ClosureValue.Remembered(bound.Length, at =>
                written[at] is { } type
                && ReadAssigned(bound[at], Specialised(type), env)
                    is { } declared
                    ? (declared, env)
                    : null)
        };
        IEnumerable<ImmutableArray<LispType?>> ways = [[]];
        foreach (var each in types) ways = [.. ways.SelectMany(way => each.Select(type => way.Add(type)))];
        var breadth = ways.Count();
        foreach (var specialisers in ways)
        {
            RequireReplaceable(generic, specialisers, "defmethod", form.Position);
            generic.Add(new Method(specialisers, body, form.Position) { Breadth = breadth });
        }

        return name;
    }

    // The type that a method's parameter holds, which for a kind of value is the type that has only it. So int is Int64,
    // as a method is chosen for int by any whole number of 64 bits.
    internal static Symbol Specialised(Symbol type) =>
        KindTypes.TryGetValue(type.Name, out var held) ? new Symbol(held) { Position = type.Position } : type;

    private static readonly Dictionary<string, string> KindTypes = BuiltInType.All.Values
        // A method for vector or lazy-seq takes values that the type Vector or LazySeq does not, so those are left.
        .Where(t => t.Kinds is [{ } kind] && kind != BuiltinType.Vector && kind != BuiltinType.LazySeq)
        .ToDictionary(t => t.Kinds![0]!.Name, t => t.Name, StringComparer.Ordinal);

    // The names in a parameter list that takes no specialisers.
    private static ImmutableArray<string> RequireParameterNames(List parameters, string form, Environment env)
    {
        RejectRestMarker(parameters, form);
        var names = ImmutableArray.CreateBuilder<string>(parameters.Count);
        foreach (var parameter in parameters)
        {
            if (parameter is not Symbol { Package: null } symbol)
                throw new EvalException(
                    $"{form}: parameters must be symbols, got {parameter.ToSyntax()}", parameter.Position);
            if (names.Contains(symbol.Name))
                throw DuplicateParameter($"{form}: duplicate parameter: {symbol.Name}", symbol, parameters);
            RequireBindable(symbol, env);
            names.Add(symbol.Name);
        }

        return names.MoveToImmutable();
    }

    // Generic functions are chosen by a fixed number of arguments.
    private static void RejectRestMarker(List parameters, string form)
    {
        foreach (var parameter in parameters)
        {
            if (IsRestMarker(parameter))
                throw new EvalException($"{form}: variadic parameters are not supported", parameter.Position);
            if (parameter is Symbol { Package: null, Name: ['&', ..] and not ("&" or "&body") } unknown)
                throw UnknownMarker(unknown);
        }
    }

    private static void RequireArity(GenericFunction generic, List parameters, string form)
    {
        if (parameters.Count != generic.Arity)
            throw new EvalException(
                $"{form}: {generic.Name} takes {generic.Arity} parameter(s) but the method has {parameters.Count}",
                parameters.Position);
    }

    private static void RequireReplaceable(
        GenericFunction generic, ImmutableArray<LispType?> specialisers, string form, SourcePosition at)
    {
        if (generic.HasBuiltInMethod(specialisers))
            throw new EvalException(
                $"{form}: the built-in method of {generic.Name} for {specialisers[0]!.Name} cannot be replaced", at);
    }

    // The built-in kinds of value that a PascalCase name, as parameters are typed with, stands for.
    private static LispType?[]? KindsNamed(string name) => BuiltInType.Named(name)?.Kinds;

    private static LispType?[] LookupTypes(SExprBase expression, Environment env, string form)
    {
        if (expression is Symbol { Package: null } symbol && !BuiltinType.TryFind(symbol.Name, out _)
            && KindsNamed(symbol.Name) is { } kinds)
        {
            var (first, then) = ScopesOf(symbol, env);
            // The program's own record of the name wins.
            if (!first.TryLookupType(symbol.Name, out _) && then?.TryLookupType(symbol.Name, out _) != true)
                return kinds;
        }

        if (expression is Symbol { Name: "Int16" or "Int32" } narrow)
            throw new EvalException($"{form}: a method is chosen by the kind of a value, and {narrow.Name} is a size", narrow.Position)
            {
                Explain = _ => new Diagnostic("Size on a method")
                {
                    Primary = new Label(default, "a method cannot be chosen by the size of a number"),
                    Hint = "Write Integer for any whole number, or Int64."
                }
            };

        return [LookupType(expression, env, form)];
    }

    // A built-in type, or a record type visible from this scope.
    private static LispType LookupType(SExprBase expression, Environment env, string form)
    {
        // "nil" reads as the value nil, not as a symbol.
        if (expression is NilValue) return BuiltinType.Nil;
        if (expression is Symbol { Package: null } symbol)
        {
            if (BuiltinType.TryFind(symbol.Name, out var builtin)) return builtin;
            var (first, then) = ScopesOf(symbol, env);
            if (first.TryLookupType(symbol.Name, out var record) || then?.TryLookupType(symbol.Name, out record) == true)
                return record;
        }

        return RefuseExtendedType(expression, form);
    }

    private static LispType RefuseExtendedType(SExprBase expression, string form) => throw UnknownExtendedType(expression, form);

    // The name that extend knows a type by, for one written as .NET or a :type writes it; null if there is none.
    private static string? ExtendNameFor(string written) => written switch
    {
        "long" or "System.Int64" or "Int64" or "System.Int32" or "Integer" => "int",
        "System.String" => "string",
        "System.Double" => "double",
        "System.Single" => "float",
        "System.Decimal" => "decimal",
        "System.Boolean" or "bool" => "boolean",
        "System.Char" => "char",
        "System.Byte" => "byte",
        "System.Numerics.BigInteger" => "bigint",
        _ => char.IsUpper(written.FirstOrDefault()) && BuiltinType.TryFind(written.ToLowerInvariant(), out _)
            ? written.ToLowerInvariant()
            : null
    };

    private static EvalException UnknownExtendedType(SExprBase expression, string form)
    {
        var written = expression.ToSyntax();
        var meant = ExtendNameFor(written);
        return new EvalException($"{form}: unknown type: {written}", expression.Position)
        {
            Explain = _ => new Diagnostic("Unknown type")
            {
                Primary = new Label(default, $"{form} knows no type by this name"),
                Hint = meant is null
                    ? $"It takes the name of a record, or one of {Suggest.Join([.. BuiltinType.Names])}."
                    : $"{form} writes this type as {meant}.",
                Fixes = meant is null || !expression.Position.IsKnown ? [] : FixEdits.Renames(expression.Position, written, [meant])
            }
        };
    }
}
