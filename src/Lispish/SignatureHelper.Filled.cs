namespace Lispish;

// A signature as the call that it is for fills it in, and the line for calling a local that holds a function.
public sealed partial class SignatureHelper
{
    // The way of calling with its type variables replaced by what the arguments other than the one at the cursor settle.
    private CallSignature Filled(CallSignature way, string text, Node list, int cursor)
    {
        // As a program writes a type variable, it reads as the name of a type.
        if (way.TypeVariables.Count > 0 && way.Parameters.Any(p => p.Type is { } type && !Unify.HasVariables(type)))
            way = way.With(way.AsWritten.Select(p => p.Type is { } type ? p with { Type = Variables(type, way.TypeVariables) } : p))
                with { Result = way.Result is { } said ? Variables(said, way.TypeVariables) : null };
        if (!way.Parameters.Any(p => p.Type is { } type && Unify.HasVariables(type))) return way;
        var settled = Inference.Settled(Arguments(way, text, list, cursor));
        return way.With(way.AsWritten.Select(parameter =>
        {
            if (parameter.Type is not { } type) return parameter;
            var filled = TypeSubstitution.Of(type, settled);
            if (ReferenceEquals(filled, type) || filled.ToString() == type.ToString()) return parameter;
            // Where the signature writes the type, it is written again.
            return parameter.Written.Contains(":type", StringComparison.Ordinal)
                ? parameter.Retyped(filled)
                : parameter with { Type = filled };
        })) with
        {
            Result = way.Result is { } result ? TypeSubstitution.Of(result, settled) : null
        };
    }

    private static TypeExpr Variables(TypeExpr type, IReadOnlyList<string> names) => type switch
    {
        NamedType { Arguments.Count: 0 } named when names.Contains(named.Name) => new TypeVariable(named.Name),
        // What a generic union is applied to is held beside its name, and left as it is.
        NamedType { Declared: null, Arguments.Count: > 0 } named =>
            new NamedType(named.Name, [.. named.Arguments.Select(a => Variables(a, names))]),
        UnionType { Declared: null } union when union.Choices.Any(c => !ReferenceEquals(c, Variables(c, names))) =>
            TypeSubstitution.Union([.. union.Choices.Select(c => Variables(c, names))]),
        FunctionType f => new FunctionType([.. f.Parameters.Select(p => Variables(p, names))], Variables(f.Result, names),
            f.Rest is null ? null : Variables(f.Rest, names), f.Keys),
        _ => type
    };

    // Each argument that is known, with the type of the parameter that it is for.
    private IEnumerable<(TypeExpr Wanted, TypeExpr Given)> Arguments(CallSignature way, string text, Node list, int cursor)
    {
        var written = list.Children.Skip(1).ToList();
        var arguments = written.Select(c => c.Start < cursor && cursor <= c.End ? null : text[c.Start..c.End]).ToList();
        // What is about to be written has a place too.
        if (!arguments.Contains(null)) arguments.Insert(written.Count(c => c.End < cursor), null);
        var form = list;
        if (Threaded(text, list) is var (thread, value, first))
        {
            form = thread;
            if (first) arguments.Insert(0, value);
            else
            {
                // It comes last, after what is still to be written.
                var required = way.Parameters.Count(p => p.Kind == ParameterKind.Positional);
                while (arguments.Count < required - 1) arguments.Add(null);
                arguments.Add(value);
            }
        }

        var keys = way.Parameters.Where(p => p.Kind == ParameterKind.Key).ToDictionary(p => ":" + p.Name);
        var placed = way.Parameters.Where(p => p.Kind != ParameterKind.Key).Select(p => p.Type).ToList();
        // With no start, the second argument of reduce is the items.
        if (way.Name == "reduce" && arguments.Count == 2 && placed is [_, _, var items, ..]) placed[1] = items;
        var rest = way.Parameters.FirstOrDefault(p => p.Kind == ParameterKind.Rest)?.Type;
        var completer = Completer;
        for (int i = 0, place = 0; i < arguments.Count; i++)
        {
            TypeExpr? wanted;
            if (arguments[i] is { } word && keys.TryGetValue(word, out var key))
                (wanted, i) = (key.Type, i + 1);
            else
            {
                wanted = place < placed.Count ? placed[place] : rest;
                place++;
            }

            if (wanted is not null && Unify.HasVariables(wanted) && i < arguments.Count && arguments[i] is { } argument
                && completer.TypeInPlaceOf(text, form, argument) is { } given && !given.Equals(TypeExpr.Any))
                yield return (wanted, given);
        }
    }

    // Where the call is a step of a threading form: that form, what the step is given, and whether it is given first.
    internal static (Node Form, string Value, bool First)? Threaded(string text, Node list)
    {
        if (list.Parent is not { Head: { } head } form) return null;
        var word = Evaluator.Unprefixed(head.TextIn(text));
        var at = form.Children.IndexOf(list);
        if (word is not ("->" or "->>" or "some->" or "some->>") || at < 2) return null;
        var before = string.Join(' ', form.Children.Take(at).Skip(1).Select(c => text[c.Start..c.End]));
        return (form, at == 2 ? before : $"({word} {before})", !word.EndsWith(">>", StringComparison.Ordinal));
    }

    // The line for a call of a local whose type says what the function takes.
    private SignatureLine? LocalFunctionLine(string text, Node list, string name, int cursor)
    {
        if (Completer.TypeInPlaceOf(text, list, name) is not { } type
            || TypeSubstitution.WithoutNil(Mismatch.Held(type)) is not FunctionType function)
            return null;
        var parameters = function.Parameters.Select(p => p.ToString()).ToList();
        if (function.Keys is { } keys) parameters.AddRange(keys.Entries.Select(e => $"[:{e.Key} {e.Type}]"));
        if (function.Rest is { } rest) parameters.Add($"& {rest}");
        var active = cursor <= list.Children[0].End ? -1 : Math.Min(PlaceAt(parameters, text, list, cursor), parameters.Count - 1);
        return Line(name, parameters, active) with
        {
            Result = function.Result.Equals(TypeExpr.Any) ? null : $"Returns {function.Result}.",
            Start = list.Start
        };
    }
}
