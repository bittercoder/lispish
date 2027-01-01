namespace Lispish;

// Which parameter the argument at the cursor is for, and the set of values that its type lists.
internal static class ValueHelp
{
    /// <param name="Parameter">The name, as a signature writes it.</param>
    /// <param name="Label">What the hint calls it.</param>
    /// <param name="Closed">Whether nothing but the values can be given.</param>
    internal sealed record Argument(string Parameter, string Label, IReadOnlyList<TypeValue> Values, bool Closed);

    // The options that forms and macros take from a set, which their signatures do not type.
    private static readonly Dictionary<(string Form, string Option), ValuesType> Options = new()
    {
        [("declare-dotnet", "effect")] = Choices.Effects,
        [("dosync", "isolation")] = Choices.IsolationLevels,
        [("dosync-async", "isolation")] = Choices.IsolationLevels,
        [("raise-error", "confidence")] = Choices.Confidences,
        [("check-arg", "confidence")] = Choices.Confidences,
        [("language", "types")] = Choices.TypeModes,
    };

    public static IEnumerable<ValuesType> OptionSets => Options.Values;

    /// <summary>The parameter that the argument at the cursor is for, or null.</summary>
    public static Parameter? ParameterAt(CallSignature way, string text, Node call, int cursor)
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
                if (i == items.Count - 1) return Key(keyword[1..]);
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
                return takes == 2 && given == at ? null : parameter;
            at += takes;
        }

        return null;

        bool IsOption(string name) =>
            Key(name) is not null || Options.ContainsKey((way.Name, name));

        // The options that are taken from a set come before what the signature says of them.
        Parameter? Key(string name) => Options.TryGetValue((way.Name, name), out var set)
            ? Parameter.Of(name, ParameterKind.Key) with { Type = set }
            : way.Parameters.FirstOrDefault(p => p.Kind == ParameterKind.Key && p.Name == name);
    }

    public static Argument? At(Evaluator evaluator, CallSignature way, string text, Node call, int cursor)
    {
        var written = way.Rules.Count == 0 ? null : SignatureHelper.WrittenBefore(way, text, call, cursor);
        return ParameterAt(way, text, call, cursor) is { } found ? Of(found) : null;

        Argument? Of(Parameter parameter)
        {
            var type = parameter.Type;
            var values = type is null ? null : Values(evaluator, text, type);
            var limit = written is null ? null : way.Rules.FirstOrDefault(r => r.Kind == RuleKind.Limit
                && r.Names[0] == parameter.Name && RuleCheck.Applies(r, RuleCheck.ValueOf(way, written, r.When!, complete: false)));
            if (limit is not null)
                values = [.. limit.Allowed.Select(a => values?.FirstOrDefault(v => v.Value.Equals(a)
                    || limit.AllowsEnum && DotNet.SameMember(v.Value, a))
                    ?? new TypeValue(a))];
            if (values is null) return null;
            // One written as [n [:drop | :slide]] is named for its first argument, and the values are of its second.
            var name = parameter.Name.Split(' ')[0];
            return new(name, parameter.Arguments == 2 ? "policy" : name, values, limit is not null || IsClosed(evaluator, text, type!));
        }
    }

    // The depth is that of the names followed, which a deftype can lead back to itself.
    internal static IReadOnlyList<TypeValue>? Values(Evaluator evaluator, string text, TypeExpr type, int depth = 0) => depth > 16 ? null : type switch
    {
        ValuesType set => set.Values,
        GenericType generic => Values(evaluator, text, generic.Body, depth + 1),
        UnionType union => union.Choices.Select(c => Values(evaluator, text, c, depth + 1)).OfType<IReadOnlyList<TypeValue>>().ToList()
            is { Count: > 0 } sets ? [.. sets.SelectMany(s => s)] : null,
        NamedType { Arguments.Count: 0 } named when BuiltInType.Named(named.Name) is null =>
            Declared(text, named.Name)
            ?? (TextTypes.Alias(text, named.Name) is { } alias ? Values(evaluator, text, alias, depth + 1) : evaluator.ChoicesNamed(named.Name)),
        _ => null
    };

    // Whether a type as the text writes it is a defenum or a .NET enum, or may be nil besides.
    public static bool IsEnum(string text, TypeExpr type, int depth = 0) =>
        TypeSubstitution.WithoutNil(type) is NamedType { Arguments.Count: 0 } named && depth <= 16
        && BuiltInType.Named(named.Name) is null
        && (Declared(text, named.Name) is not null
            || (TextTypes.Alias(text, named.Name) is { } alias
                ? IsEnum(text, alias, depth + 1)
                : DotNet.TryFindType(named.Name, out var found) && found.IsEnum));

    private static bool IsClosed(Evaluator evaluator, string text, TypeExpr type) => type switch
    {
        ValuesType set => !set.Open,
        UnionType union => union.Choices.All(c => c.Equals(TypeExpr.Nil) || IsClosed(evaluator, text, c)),
        _ => Values(evaluator, text, type) is not null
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
