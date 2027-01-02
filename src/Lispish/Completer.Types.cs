namespace Lispish;

public sealed partial class Completer
{
    /// <summary>The signature of a function that another file defines, where a host can see other files.</summary>
    internal Func<string, int, CallSignature?>? Elsewhere { get; init; }

    internal Func<string, string, string?>? Worked { get; init; }

    /// <summary>The constraints that other files bring, where a host can see them.</summary>
    internal Func<IEnumerable<(string Name, Constraint Constraint)>>? RequiredConstraints { get; init; }

    private SignatureHelper Signatures => new(evaluator)
    {
        Imported = Imported, Forms = Forms, Elsewhere = Elsewhere, Worked = Worked, RequiredConstraints = RequiredConstraints,
        RequiredConversions = RequiredConversions
    };

    // Every constraint that a type in the text can name, built in or not.
    internal IReadOnlyDictionary<string, Constraint> ConstraintsSeen(string text)
    {
        var found = new Dictionary<string, Constraint>(StringComparer.Ordinal);
        foreach (var constraint in Constraint.BuiltIns) found[constraint.Name] = constraint;
        foreach (var (name, constraint) in evaluator.ConstraintsInSession()) found[name] = constraint;
        foreach (var (name, export) in RequiredLibraries.In(text))
            if (export.Constraint is { } constraint) found[name] = constraint;
        foreach (var (name, constraint) in RequiredConstraints?.Invoke() ?? []) found[name] = constraint;
        foreach (var (name, constraint) in TextTypes.Constraints(text)) found[name] = constraint;
        return found;
    }

    // Those that a call in the text may use: the session's, the required files' and the text's own.
    internal Conversions DeclaredConversions(string text)
    {
        var found = evaluator.ConversionsInSession();
        foreach (var conversion in (RequiredConversions?.Invoke() ?? []).Concat(TextTypes.Conversions(text)))
            found.Add(conversion);
        return found;
    }

    internal Func<IEnumerable<UserConversion>>? RequiredConversions { get; set; }

    private ValueHelp.Argument? ArgumentAt(string text, int cursor) => Signatures.ArgumentAt(text, cursor);

    // What can be written at the cursor of a parameter's type, or as an argument that takes one of a set of values.
    private Completions? TypedCompletions(string text, int start, int cursor)
    {
        var typed = text[start..cursor];
        if (typed.Length > 0 && typed.IndexOfAny(['/', '.']) >= 0) return null;
        if (InDeclaration(text, start, cursor) is { } rule) return rule;
        if (InDotNetDeclaration(text, start, cursor) is { } member) return member;
        if (ShapeKeys(text, start, cursor) is { } keys) return keys;
        if (ShapeValues(text, start, cursor) is { } held) return held;
        if (TypePlace.At(text, Syntax.Of(text), start, cursor) is { } place) return InType(text, start, cursor, place);
        if (typed.Length > 0 && typed[0] != ':') return null;

        var argument = ArgumentAt(text, cursor);
        if (argument is null) return null;
        var offered = ValueCompletions(start, typed, argument.Values);
        // A name that holds one of the values is offered before them.
        if (FittingNames(text, start, cursor) is { Count: > 0 } names)
            offered = WithNames(offered, names);
        // Where other types are allowed too, what matches no value is completed as anything else is.
        return offered.Items.Count == 0 && !argument.Closed ? null : offered;
    }

    private static Completions WithNames(Completions values, IReadOnlyList<string> names) => values with
    {
        Items = [.. names, .. values.Items],
        Details = [.. names.Select(_ => (string?)null), .. values.Items.Select((_, i) => values.Detail(i))],
        Kinds = [.. names.Select(_ => "local"), .. values.Items.Select((_, i) => values.Kind(i))]
    };

    // Within (declare-dotnet Type ...): the names of the type's members, and the effects.
    private Completions? InDotNetDeclaration(string text, int start, int cursor)
    {
        var chain = CompletionScope.Around(Syntax.Of(text), cursor);
        var form = chain.FindLast(n => n.Head is { } head && text[head.Start..head.End] == "declare-dotnet");
        if (form is null || form.Children.Count < 2) return null;
        var typed = text[start..cursor];
        var list = chain[^1].Kind == NodeKind.List ? chain[^1] : form;
        var before = list.Children.Where(c => c.End <= start && c.Start < start).Select(c => text[c.Start..c.End]).ToList();
        if (before is [.., ":effect"])
            return Matching(start, typed, DotNetDeclaration.Effects, kind: _ => "keyword") with { Exclusive = true };
        if (list == form || before is not ["member"]) return null;

        var written = text[form.Children[1].Start..form.Children[1].End];
        if (DotNetDeclarations.Named(written) is not { } type) return null;
        return Matching(start, typed, DotNetDeclarations.MemberNames(type), kind: _ => "method") with { Exclusive = true };
    }

    // Within (declare rule...): the rules, the names of the function's parameters, and the values that :when can ask for.
    private Completions? InDeclaration(string text, int start, int cursor)
    {
        var chain = CompletionScope.Around(Syntax.Of(text), cursor);
        var at = chain.FindLastIndex(n => n.Kind == NodeKind.List && DeclaredRules.IsDeclaration(text, n));
        if (at < 1) return null;
        // "pure" stands on its own, not in a rule.
        if (chain.Count <= at + 1 || chain[at + 1].Kind != NodeKind.List)
            return cursor > start && DeclaredRules.Pure.StartsWith(text[start..cursor], StringComparison.Ordinal)
                ? Matching(start, text[start..cursor], [DeclaredRules.Pure], _ => DeclaredRules.PureDoc, _ => "special-form")
                : null;
        var (definition, rule) = (chain[at - 1], chain[at + 1]);
        // A macro declares its shape, and no rules.
        if (definition.Head is { } head && text[head.Start..head.End] == "defmacro") return null;
        var typed = text[start..cursor];
        var before = rule.Children.Where(c => c.Start < start && c.End <= start).Select(c => text[c.Start..c.End]).ToList();
        if (before.Count == 0)
            return Matching(start, typed, DeclaredRules.Words.Keys, name => DeclaredRules.Words[name].Doc, _ => "special-form")
                with { Exclusive = true };

        var parameters = TextDefinition.Of(text, definition) is { } found
            ? SignatureHelper.SignatureOf("", text, found)
            : TextDefinition.FunctionParameters(text, definition) is { } written
                ? SignatureHelper.SignatureOf("", text, new(written, written, 0))
                : null;
        if (parameters is null) return null;

        var when = before.IndexOf(":when");
        if (when >= 0 && before.Count == when + 2 || chain.Count > at + 2 && when >= 0 && before.Count >= when + 2)
        {
            var deciding = parameters.Parameters.FirstOrDefault(p => p.Name == before[when + 1]);
            return deciding?.Type is { } type && ValueHelp.ValuesWritten(evaluator, text, type.ToString()) is { } values
                ? ValueCompletions(start, typed, values)
                : null;
        }

        if (before is ["limit", var limited, ..] && chain.Count > at + 2)
            return parameters.Parameters.FirstOrDefault(p => p.Name == limited)?.Type is { } of
                && ValueHelp.ValuesWritten(evaluator, text, of.ToString()) is { } choices
                    ? ValueCompletions(start, typed, choices)
                    : null;

        if (typed.StartsWith(':'))
            return Matching(start, typed, [":when"], _ => null, _ => "keyword") with { Exclusive = true };
        var names = parameters.Parameters.Select(p => p.Name).Where(n => !before.Contains(n));
        return Matching(start, typed, names, _ => null, _ => "local") with { Exclusive = true };
    }

    private Completions? InType(string text, int start, int cursor, TypePlace.Found place)
    {
        var typed = text[start..cursor];
        if (place.Part == TypePlace.Part.Key) return ComputedKeys(text, start, cursor, place);
        if (typed.StartsWith(':') && place.Part is not (TypePlace.Part.Marker or TypePlace.Part.Bounds or TypePlace.Part.Default))
            return null;
        // Another constraint may follow one that takes nothing.
        if (place is { Part: TypePlace.Part.Other, Head: not null, List: { } list }
            && list.Children.LastOrDefault(c => c.End <= start && c.Start < start) is { } last && text[last.Start] == ':'
            && ConstraintsSeen(text).GetValueOrDefault(text[(last.Start + 1)..last.End]) is { Parameters.Count: 0 })
            place = place with { Part = TypePlace.Part.Bounds };
        switch (place.Part)
        {
            case TypePlace.Part.Marker when place.Head == TypePlace.Defaulted && typed.Length > 0:
                var keywords = Keywords(text, start, cursor).Items;
                return Matching(start, typed, [.. keywords, ":type"], kind: _ => "keyword");
            case TypePlace.Part.Marker when typed.Length == 0 || typed[0] == ':':
                return Matching(start, typed, [":type"], _ => "The type of the parameter", _ => "keyword") with { Exclusive = true };
            case TypePlace.Part.Type:
                var named = Types(text, start, start);
                string[] operators = ["or", "and", "one-of", "where", "Tuple", "fn"];
                // In the order that Types gives them, with what only a declared type can say after the types.
                var all = named.Items.Concat(BuiltInType.All.Keys).Concat(operators).Distinct().ToList();
                var order = all.Select((item, i) => (item, i)).ToDictionary(p => p.item, p => p.i);
                string Kind(string name) => order[name] < named.Items.Count ? named.Kind(order[name])! : "built-in-type";
                return Matching(start, typed, all, TypeHelp.DocOf, Kind,
                    name => Kind(name) == "namespace" ? all.Count : order[name]) with { Exclusive = true };
            case TypePlace.Part.Operator:
                return Matching(start, typed, TypeHelp.Operators.Keys, name => TypeHelp.Operators[name].Doc, _ => "type") with { Exclusive = true };
            case TypePlace.Part.Bounds:
                var stands = TextTypes.Alias(text, place.Head!) ?? evaluator.AliasInSession(place.Head!);
                var narrowed = stands ?? new NamedType(place.Head!);
                var narrowing = ConstraintsSeen(text).Where(c => c.Value.Suits(narrowed, place.Head!))
                    .ToDictionary(c => ":" + c.Key, c => c.Value.Doc);
                var written = place.List!.Children.Where(c => c.Start != start).Select(c => text[c.Start..c.End]).ToHashSet();
                return typed.Length == 0 || typed[0] == ':'
                    ? Matching(start, typed, narrowing.Keys.Where(b => !written.Contains(b)),
                        name => narrowing[name], _ => "keyword") with { Exclusive = true }
                    : null;
            case TypePlace.Part.Default when typed.Length == 0 || typed[0] == ':':
                var type = text[place.Written!.Start..place.Written.End];
                return ValueHelp.ValuesWritten(evaluator, text, type) is { } values ? ValueCompletions(start, typed, values) : null;
            default:
                return null;
        }
    }

    // The keys that a computed type can name, or the parameter of a match-arg and then its values.
    private Completions? ComputedKeys(string text, int start, int cursor, TypePlace.Found place)
    {
        var typed = text[start..cursor];
        var list = place.List!;
        var written = list.Children.Where(c => c.Start != start).Select(c => text[c.Start..c.End]).ToList();
        var before = list.Children.Skip(1).Count(c => c.Start < start && c.End <= start);
        if (place.Head != MatchArg.Word)
        {
            var shape = ReadInText(text, list.Children[1], TextTypes.Named(text, evaluator)) is { } type ? ComputedTypes.ShapeOf(type) : null;
            var entries = (shape?.Entries ?? []).ToDictionary(e => ":" + e.Key, e => e.Type.ToString());
            return Matching(start, typed, entries.Keys.Where(k => !written.Contains(k)), k => entries[k], _ => "keyword")
                with { Exclusive = true };
        }

        if (list.Parent is not { } definition
            || (TextDefinition.Of(text, definition)?.Parameters ?? TextDefinition.FunctionParameters(text, definition)) is not { } found)
            return null;
        var parameters = SignatureHelper.SignatureOf("", text, new(found, found, 0)).Parameters;
        if (before == 0)
            return Matching(start, typed, parameters.Select(p => p.Name), _ => null, _ => "local") with { Exclusive = true };

        var chosen = text[list.Children[1].Start..list.Children[1].End];
        return parameters.FirstOrDefault(p => p.Name == chosen)?.Type is { } of
               && ValueHelp.ValuesWritten(evaluator, text, of.ToString()) is { } values
            ? ValueCompletions(start, typed, [.. values.Where(v => !written.Contains(v.Value.ToSyntax()))])
            : null;
    }

    // What a computed type, or a name that was given to one, works out to where the cursor is.
    private NameHelp? ComputedHelp(string name, string text, TypePlace.Found place)
    {
        if (place.List is { Children: [var head, ..] } list && text[head.Start..head.End] == name
            && ReadInText(text, list, TextTypes.Named(text, evaluator)) is { Spelling.Rule: not null } worked)
        {
            var op = TypeHelp.Operators.GetValueOrDefault(name);
            var here = $"Here it is `{worked}`.";
            return new(op?.Signature ?? worked.Spelling.Rule, "type", op is null ? here : $"{op.Doc}\n\n{here}", op?.Example);
        }

        return place.Part == TypePlace.Part.Type
               && (TextTypes.Alias(text, name) ?? evaluator.AliasInSession(name)) is { Spelling.Rule: { } rule } alias
            ? new(rule, "type", $"Worked out to `{alias.WorkedOut}`.", null)
            : null;
    }

    private static Completions ValueCompletions(int start, string typed, IReadOnlyList<TypeValue> values)
    {
        var offered = values.Where(v => v.Value is not NilValue)
            .Select(v => (Written: v.Value.ToSyntax(), v.Description))
            // As a member of an enum is found: whatever the case, and wherever the hyphens are.
            .Where(v => v.Written.Replace("-", "").StartsWith(typed.Replace("-", ""), StringComparison.OrdinalIgnoreCase))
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
        if (TypePlace.At(text, Syntax.Of(text), start, cursor) is { } place)
        {
            if (IsConstraintKey(name, text, place)
                && ConstraintsSeen(text).GetValueOrDefault(name[1..]) is { } constraint)
                return new(constraint.SignatureAs(name[1..]), "constraint", constraint.Doc, null);
            if (ComputedHelp(name, text, place) is { } computed) return computed;
            var asOperator = place.Part == TypePlace.Part.Operator || name == place.Head
                || place.Part == TypePlace.Part.Type && name is "or" or "and" or "where" or "one-of" or "suggest";
            if (asOperator && TypeHelp.Operators.TryGetValue(name, out var op))
                return new(op.Signature, "type", op.Doc, op.Example);
            if (place.Part == TypePlace.Part.Type && TypeHelp.DocOf(name) is { } doc && !IsOwnType(name, text))
            {
                var bracketed = TypeHelp.Operators.GetValueOrDefault(name);
                return new(bracketed?.Signature, "built-in-type", doc, bracketed?.Example);
            }
            if (place.Part == TypePlace.Part.Default && ValueHelp.ValuesWritten(evaluator, text, text[place.Written!.Start..place.Written.End]) is { } defaults)
                return HelpOfValue(defaults, name);
            return null;
        }

        if (!name.StartsWith(':')) return null;
        var argument = ArgumentAt(text, cursor);
        return argument is null ? null : HelpOfValue(argument.Values, name);
    }

    // The cursor is on a key such as :min, or on the value that follows it. In a set of values or a shape, a keyword is
    // not a constraint.
    private static bool IsConstraintKey(string name, string text, TypePlace.Found place) =>
        name.StartsWith(':')
        && (place.Part == TypePlace.Part.Bounds
            || place.Part == TypePlace.Part.Other && place.Head is not ("one-of" or "suggest" or "fn" or "where")
            && place.List is { Kind: NodeKind.List } list
            && list.Children.Any(c => text.AsSpan(c.Start, c.End - c.Start).SequenceEqual(name)));

    // A record or class of the program's own has the name before a built-in type does.
    private bool IsOwnType(string name, string text) =>
        Written(text, Syntax.Of(text), -1, Forms).ContainsKey(name) || RequiredLibraries.In(text).ContainsKey(name)
        || evaluator.ProgramTypesInScope().Any(t => t.Name == name);

    private static NameHelp? HelpOfValue(IReadOnlyList<TypeValue> values, string name) =>
        (values.FirstOrDefault(v => v.Value.ToSyntax() == name)
         ?? values.FirstOrDefault(v => v.Value is KeywordValue of && name is [':', .. var written] && DotNet.SameMember(of.Name, written))) is { } value
            ? new(null, "keyword", value.Description, null)
            : null;
}
