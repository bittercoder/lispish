namespace Lispish;

// Which parameter the argument at the cursor is for, and the set of values that its type lists.
internal static class ValueHelp
{
    internal sealed record Argument(string Parameter, IReadOnlyList<TypeValue> Values);

    // The options that forms and macros take from a set, which their signatures do not type.
    private static readonly Dictionary<(string Form, string Option), ValuesType> Options = new()
    {
        [("dosync", "isolation")] = Choices.IsolationLevels,
        [("dosync-async", "isolation")] = Choices.IsolationLevels,
        [("raise-error", "confidence")] = Choices.Confidences,
        [("check-arg", "confidence")] = Choices.Confidences,
    };

    public static Argument? At(Evaluator evaluator, CallSignature way, string text, Node call, int cursor)
    {
        var start = SourceReaders.Of(text).NameStart(cursor);
        var items = call.Children.Skip(1).Where(c => c.Start < start && c.End <= start).ToList();
        string Word(Node node) => text[node.Start..node.End];

        var required = way.Parameters.Count(p => p.Kind == ParameterKind.Positional && !p.Written.StartsWith('['));
        var given = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Kind == NodeKind.Atom && Word(items[i]) is [':', ..] keyword
                && given >= required && IsOption(keyword[1..]))
            {
                if (i == items.Count - 1) return Option(keyword[1..]);
                i++;
                continue;
            }

            given++;
        }

        var at = 0;
        foreach (var parameter in way.Parameters)
        {
            if (parameter.Kind == ParameterKind.Key) continue;
            var takes = parameter.Kind == ParameterKind.Rest ? int.MaxValue : parameter.Arguments;
            if (given < at + (long)takes)
                // One written as [n policy] takes its values as the second.
                return takes == 2 && given == at ? null : Of(parameter);
            at += takes;
        }

        return null;

        bool IsOption(string name) =>
            way.Parameters.Any(p => p.Kind == ParameterKind.Key && p.Name == name) || Options.ContainsKey((way.Name, name));

        Argument? Option(string name) =>
            Options.TryGetValue((way.Name, name), out var set) ? new(name, set.Values)
            : way.Parameters.FirstOrDefault(p => p.Kind == ParameterKind.Key && p.Name == name) is { } key ? Of(key) : null;

        Argument? Of(Parameter parameter) =>
            parameter.Type is { } type && Values(evaluator, text, type) is { } values ? new(parameter.Name, values) : null;
    }

    private static IReadOnlyList<TypeValue>? Values(Evaluator evaluator, string text, TypeExpr type) => type switch
    {
        ValuesType set => set.Values,
        UnionType union => union.Choices.Select(c => Values(evaluator, text, c)).FirstOrDefault(v => v is not null),
        NamedType { Arguments.Count: 0 } named when BuiltInType.Named(named.Name) is null =>
            Declared(text, named.Name) ?? evaluator.ChoicesNamed(named.Name),
        _ => null
    };

    /// <summary>The values of a type as the text writes it.</summary>
    public static IReadOnlyList<TypeValue>? ValuesWritten(Evaluator evaluator, string text, string written)
    {
        try
        {
            return Parser.ParseAll(written) is [var type] ? Values(evaluator, text, TypeSyntax.Read(type)) : null;
        }
        catch (Exception e) when (e is ParseException or EvalException)
        {
            return null;
        }
    }

    // The values of a defenum that the text writes, which may not have run.
    private static IReadOnlyList<TypeValue>? Declared(string text, string name)
    {
        foreach (var node in Syntax.Of(text).Top)
        {
            if (node.Children is not [var head, var named, ..] || text[head.Start..head.End] != "defenum"
                || text[named.Start..named.End] != name || HalfWritten.Forms(text, node.Start, node.End) is not [List form])
                continue;
            try
            {
                return Evaluator.ReadDefenum(form).Values;
            }
            catch (EvalException)
            {
                return null;
            }
        }

        return null;
    }
}
