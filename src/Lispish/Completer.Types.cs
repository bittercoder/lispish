namespace Lispish;

public sealed partial class Completer
{
    /// <summary>The signature of a function that another file defines, where a host can see other files.</summary>
    internal Func<string, int, CallSignature?>? Elsewhere { get; init; }

    // What can be written at the cursor of a parameter's type, or as an argument that takes one of a set of values.
    private Completions? TypedCompletions(string text, int start, int cursor)
    {
        var typed = text[start..cursor];
        if (typed.Length > 0 && typed.IndexOfAny(['/', '.']) >= 0) return null;
        if (TypePlace.At(text, Read(text), start, cursor) is { } place) return InType(text, start, cursor, place);
        if (typed.Length > 0 && typed[0] != ':') return null;

        var argument = new SignatureHelper(evaluator) { Imported = Imported, Forms = Forms, Elsewhere = Elsewhere }
            .ArgumentAt(text, cursor);
        return argument is null ? null : ValueCompletions(start, typed, argument.Values);
    }

    private Completions? InType(string text, int start, int cursor, TypePlace.Found place)
    {
        var typed = text[start..cursor];
        if (typed.StartsWith(':') && place.Part is not (TypePlace.Part.Marker or TypePlace.Part.Bounds or TypePlace.Part.Default))
            return null;
        switch (place.Part)
        {
            case TypePlace.Part.Marker when typed.Length == 0 || typed[0] == ':':
                return Matching(start, typed, [":type"], _ => "The type of the parameter", _ => "keyword") with { Exclusive = true };
            case TypePlace.Part.Type:
                var types = Types(text, start, cursor);
                string[] operators = ["or", "one-of", "where"];
                var found = Matching(start, typed, [.. Types(text, start, start).Items, .. BuiltInType.All.Keys, .. operators],
                    name => TypeHelp.DocOf(name), name => KindOfType(types, name),
                    name => operators.Contains(name) ? 3 : TypeRank(types, name));
                return found with { Exclusive = true };
            case TypePlace.Part.Operator:
                return Matching(start, typed, TypeHelp.Operators.Keys, name => TypeHelp.Operators[name].Doc, _ => "type") with { Exclusive = true };
            case TypePlace.Part.Bounds:
                string[] bounds = place.Head switch
                {
                    "Integer" or "Number" => [":min", ":max"],
                    "String" => [":min-length", ":max-length", ":matches"],
                    _ => [":min-length", ":max-length"]
                };
                var written = place.List!.Children.Where(c => c.Start != start).Select(c => text[c.Start..c.End]).ToHashSet();
                return typed.Length == 0 || typed[0] == ':'
                    ? Matching(start, typed, bounds.Where(b => !written.Contains(b)), _ => null, _ => "keyword") with { Exclusive = true }
                    : null;
            case TypePlace.Part.Default when typed.Length == 0 || typed[0] == ':':
                var type = text[place.Written!.Start..place.Written.End];
                return ValueHelp.ValuesWritten(evaluator, text, type) is { } values ? ValueCompletions(start, typed, values) : null;
            default:
                return null;
        }
    }

    private static string KindOfType(Completions types, string name)
    {
        for (var i = 0; i < types.Items.Count; i++)
            if (types.Items[i] == name)
                return types.Kind(i) ?? "type";
        return "built-in-type";
    }

    private static int TypeRank(Completions types, string name)
    {
        for (var i = 0; i < types.Items.Count; i++)
            if (types.Items[i] == name)
                return 1;
        return 2;
    }

    private static Completions ValueCompletions(int start, string typed, IReadOnlyList<TypeValue> values)
    {
        var offered = values.Where(v => v.Value is not NilValue)
            .Select(v => (Written: v.Value.ToSyntax(), v.Description))
            .Where(v => v.Written.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            .ToList();
        // In the order they were declared, and nothing once the only one is written in full.
        return offered.Count == 0 || offered is [var only] && only.Written == typed
            ? Completions.None with { Exclusive = true }
            : new(start, [.. offered.Select(v => v.Written)], [.. offered.Select(v => v.Description)],
                [.. offered.Select(_ => "keyword")], Exclusive: true);
    }

    // What is said of a word of a type, or of a value, where the cursor is on one.
    internal NameHelp? TypedHelp(string name, string text, int cursor)
    {
        var start = SourceReaders.Of(text).NameStart(cursor);
        if (TypePlace.At(text, Read(text), start, cursor) is { } place)
        {
            var asOperator = place.Part == TypePlace.Part.Operator || name == place.Head
                || place.Part == TypePlace.Part.Type && name is "or" or "where" or "one-of" or "suggest";
            if (asOperator && TypeHelp.Operators.TryGetValue(name, out var op))
                return new(op.Signature, "type", op.Doc, op.Example);
            if (place.Part == TypePlace.Part.Type && TypeHelp.DocOf(name) is { } doc && !Written(text, Read(text), -1, Forms).ContainsKey(name))
                return new(null, "built-in-type", doc, null);
            if (place.Part == TypePlace.Part.Default && ValueHelp.ValuesWritten(evaluator, text, text[place.Written!.Start..place.Written.End]) is { } defaults)
                return HelpOfValue(defaults, name);
            return null;
        }

        if (!name.StartsWith(':')) return null;
        var argument = new SignatureHelper(evaluator) { Imported = Imported, Forms = Forms, Elsewhere = Elsewhere }
            .ArgumentAt(text, cursor);
        return argument is null ? null : HelpOfValue(argument.Values, name);
    }

    private static NameHelp? HelpOfValue(IReadOnlyList<TypeValue> values, string name) =>
        values.FirstOrDefault(v => v.Value.ToSyntax() == name) is { } value
            ? new(null, "keyword", value.Description, null)
            : null;
}
