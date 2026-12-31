namespace Lispish;

// Whether the arguments of a call keep a function's rules, both as it runs and as it is read.
internal static class RuleCheck
{
    // A rule that is broken, and the parameter at fault: the one that should not be given, or that is missing.
    public sealed record Broken(ArgumentRule Rule, string Name);

    /// <param name="given">Whether an argument is written for a parameter.</param>
    /// <param name="valueOf">The value a parameter has, or null where it cannot be told.</param>
    /// <param name="complete">Whether no more arguments are to come.</param>
    public static IEnumerable<Broken> Of(IReadOnlyList<ArgumentRule> rules, Func<string, bool> given,
        Func<string, SExprBase?> valueOf, bool complete)
    {
        foreach (var rule in rules)
        {
            var value = rule.When is null ? null : valueOf(rule.When);
            bool? applies = value is null ? null : Applies(rule, value);
            switch (rule.Kind)
            {
                case RuleKind.Only when applies == false:
                    foreach (var name in rule.Names.Where(given)) yield return new(rule, name);
                    break;
                case RuleKind.Require when applies == true && complete:
                    foreach (var name in rule.Names.Where(n => !given(n))) yield return new(rule, name);
                    break;
                case RuleKind.Limit when applies == true && given(rule.Names[0]):
                    if (valueOf(rule.Names[0]) is { } taken && !rule.Allowed.Any(a => Same(taken, a, rule.AllowsEnum)))
                        yield return new(rule, rule.Names[0]);
                    break;
                case RuleKind.ExactlyOne or RuleKind.AtMostOne or RuleKind.Together:
                    var written = rule.Names.Where(given).ToList();
                    if (rule.Kind != RuleKind.Together && written.Count > 1) yield return new(rule, written[1]);
                    else if (complete && written.Count == 0 && rule.Kind == RuleKind.ExactlyOne)
                        yield return new(rule, rule.Names[0]);
                    else if (complete && written.Count > 0 && rule.Kind == RuleKind.Together && written.Count < rule.Names.Count)
                        yield return new(rule, rule.Names.First(n => !given(n)));
                    break;
            }
        }
    }

    // What is written for each parameter: the keyword before it, if it is named, and the argument.
    public static Dictionary<string, (T? Keyword, T? Value)> Written<T>(CallSignature signature, IReadOnlyList<T> items,
        Func<T, string?> keywordName, out bool fits) where T : class
    {
        var written = new Dictionary<string, (T?, T?)>(StringComparer.Ordinal);
        var placed = signature.Parameters.Where(p => p.Kind is ParameterKind.Positional or ParameterKind.Optional).ToList();
        var rest = signature.Parameters.FirstOrDefault(p => p.Kind == ParameterKind.Rest);
        fits = true;
        for (var i = 0; i < items.Count; i++)
        {
            if (i < placed.Count) written[placed[i].Name.TrimEnd()] = (null, items[i]);
            else if (keywordName(items[i]) is { } name && signature.Parameters.Any(p => p.Kind == ParameterKind.Key && p.Name == name))
            {
                var value = i + 1 < items.Count ? items[i + 1] : null;
                fits &= written.TryAdd(name, (items[i], value)) && value is not null;
                if (rest is not null) written.TryAdd(rest.Name.TrimEnd(), (null, items[i]));
                i++;
            }
            else if (rest is not null) written.TryAdd(rest.Name.TrimEnd(), (null, items[i]));
            else fits = false;
        }

        return written;
    }

    // The value a parameter has in a call as it is written, or null where it cannot be told. Where more may be written, a
    // parameter that is not has no value yet.
    public static SExprBase? ValueOf(CallSignature signature, IReadOnlyDictionary<string, (SExprBase? Keyword, SExprBase? Value)> written,
        string name, bool complete)
    {
        var parameter = signature.Parameters.FirstOrDefault(p => p.Name.TrimEnd() == name);
        if (parameter is null || parameter.Kind == ParameterKind.Rest) return null;
        if (written.TryGetValue(name, out var found)) return Literal(found.Value);
        if (!complete) return null;
        return parameter.Default is not { } fallback ? NilValue.Instance : Literal(Read(fallback));
    }

    private static SExprBase? Literal(SExprBase? value) => value is not null && TypeSyntax.IsLiteral(value) ? value : null;

    public static SExprBase? Read(string written)
    {
        try
        {
            return Parser.ParseAll(written) is [var read] ? read : null;
        }
        catch (ParseException)
        {
            return null;
        }
    }

    public static bool Applies(ArgumentRule rule, SExprBase? value) =>
        value is not null && rule.Matches.Any(m => Same(value, m, rule.MatchesEnum));

    // The names that a call, as far as it is written, can no longer be given.
    public static HashSet<string> Excluded(IReadOnlyList<ArgumentRule> rules, Func<string, bool> given,
        Func<string, SExprBase?> writtenValue)
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in rules.SelectMany(r => r.Names).Distinct().Where(n => !given(n)))
            if (Of(rules, n => n == name || given(n), n => n == name ? null : writtenValue(n), complete: false)
                .Any(b => b.Rule.Names.Contains(name)))
                excluded.Add(name);
        return excluded;
    }

    // A keyword written for an enum has become that member by the time a default is looked at, and two spellings of a
    // member are still keywords as a call is read.
    private static bool Same(SExprBase value, SExprBase written, bool isEnum) =>
        value.Equals(written)
        || written is KeywordValue keyword && value switch
        {
            DotNetObject { Value: Enum member } => DotNet.SameMember(member.ToString(), keyword.Name),
            KeywordValue other => isEnum && DotNet.SameMember(other.Name, keyword.Name),
            _ => false
        };

    public static EvalException Error(string function, Broken broken, Func<string, bool> isKey,
        Func<string, bool> given, Func<string, SExprBase?> valueOf, SourcePosition written, SourcePosition at)
    {
        var (rule, name) = broken;
        string Shown(string parameter) => isKey(parameter) ? ":" + parameter : parameter;
        string Values(IReadOnlyList<SExprBase> values) =>
            Suggest.Join(values.Select(v => v.ToSyntax()).ToList(), "or");
        string All(IEnumerable<string> names) => Suggest.Join(names.Select(Shown).ToList(), "and");
        var condition = rule.When is null ? "" : $"when {Shown(rule.When)} is {Values(rule.Matches)}";
        var present = rule.Names.Where(given).ToList();

        var (message, label, hint) = rule.Kind switch
        {
            RuleKind.Only => (
                $"{Shown(name)} is allowed only {condition}, but it is {valueOf(rule.When!)!.ToSyntax()}",
                $"{Shown(name)} is not allowed here",
                $"Take out {Shown(name)}, or give {Shown(rule.When!)} as {Values(rule.Matches)}."),
            RuleKind.Require => (
                $"{Shown(name)} is required {condition}",
                $"{Shown(name)} is missing",
                $"Add {Shown(name)}."),
            RuleKind.Limit => (
                $"{Shown(name)} must be {Values(rule.Allowed)} {condition}, but was given {valueOf(name)!.ToSyntax()}",
                $"{Shown(name)} cannot be this {condition}",
                $"Give {Shown(name)} as {Values(rule.Allowed)}."),
            RuleKind.ExactlyOne when present.Count == 0 => (
                $"give exactly one of {All(rule.Names)}, but {(rule.Names.Count == 2 ? "neither" : "none")} was given",
                $"{All(rule.Names)} are missing",
                $"Add {Suggest.Join(rule.Names.Select(Shown).ToList(), "or")}."),
            RuleKind.ExactlyOne or RuleKind.AtMostOne => (
                $"give {(rule.Kind == RuleKind.ExactlyOne ? "exactly" : "at most")} one of {All(rule.Names)}, but {All(present)} were given",
                $"{Shown(name)} cannot be given with {Shown(present[0])}",
                $"Take out {Shown(name)} or {Shown(present[0])}."),
            _ => (
                $"{All(rule.Names)} go together, but {Shown(name)} was not given",
                $"{Shown(name)} is missing",
                $"Add {Shown(name)}, or take out {All(present)}.")
        };

        message = $"{function}: {message}";
        return new EvalException(message, written.IsKnown ? written : at)
        {
            Explain = _ => new Diagnostic("Argument rule")
            {
                Primary = new Label(default, label),
                Secondary = rule.At.IsKnown ? [new Label(rule.At, "the rule is declared here")] : [],
                Text = message,
                Hint = hint
            }
        };
    }
}
