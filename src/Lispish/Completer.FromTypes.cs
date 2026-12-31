using Lispish.LanguageServer;

namespace Lispish;

// Completing from the types of what is already written: members, keys, the cases and values that are compared, and the
// names that fit a parameter.
public sealed partial class Completer
{
    private Completions? FromTypes(string text, int start, int cursor)
    {
        if (CompletionScope.Around(Syntax.Of(text), cursor) is not [.., { Kind: NodeKind.List } list]) return null;
        var typed = text[start..cursor];
        var isHead = start > 0 && (text[start - 1] == '(' && list.Start == start - 1
                                   || text[start - 1] == '?' && list.Start == start - 2);
        if (isHead && typed is ['.', ..] && typed.LastIndexOf('.') == 0) return TargetMembers(text, start, cursor, list);
        if (isHead && typed is [':', ..]) return TargetKeys(text, start, cursor, list);
        return Alternatives(text, start, cursor, list);
    }

    // What is written after the head of a call: what the member or key is read from.
    private TypeExpr? TargetType(string text, int start, Node list) =>
        list.Children.FirstOrDefault(c => c.Start > start) is { } target
            ? TypeWritten(text, list, Word(text, target))
            : null;

    private static string Word(string text, Node node) => text[node.Start..Math.Min(node.End, text.Length)];

    // The type of an expression as if it were written where the form is, which keeps the names that the form sees.
    private TypeExpr? TypeWritten(string text, Node form, string expression) =>
        TypesWritten(text, form, [expression])[0];

    private IReadOnlyList<TypeExpr?> TypesWritten(string text, Node form, IReadOnlyList<string> expressions)
    {
        var without = text[..form.Start] + (form.Closed ? text[form.End..] : "");
        var (closed, offset) = Closed(without, form.Start, form.Start, $"(do {string.Join(' ', expressions)})");
        var found = Read(null);
        // .NET's account of a value is asked only where Lispish has none, as it loses types such as Integer.
        if (found.Any(t => t is null || t.ToString() == "Any" && t.Declared is null))
            found = [.. found.Zip(Read(Foreign), (own, other) => own is null || own.ToString() == "Any" && own.Declared is null ? other : own)];
        return found;

        IReadOnlyList<TypeExpr?> Read(Func<SExprBase, string, Inference, Func<string, Inferred?>, Inferred?>? foreign)
        {
            var types = Server.ForCheck(() => evaluator).TypesAt(closed, offset, foreign);
            return types.Count == expressions.Count ? types : [.. expressions.Select(_ => (TypeExpr?)null)];
        }
    }

    private Completions? TargetMembers(string text, int start, int cursor, Node list)
    {
        if (TargetType(text, start, list) is not { } type || ClrType(type) is not { } held) return null;
        var members = InstanceMembers(held).GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First().Detail);
        return Matching(start + 1, text[(start + 1)..cursor], members.Keys, name => members[name], _ => "member")
            with { Exclusive = true };
    }

    private Completions? TargetKeys(string text, int start, int cursor, Node list)
    {
        var typed = text[start..cursor];
        if (list.Children.Any(c => c.Start > start))
            return TargetType(text, start, list) is { } type && KeysOf(text, type) is { Count: > 0 } keys
                ? Matching(start, typed, keys.Keys, name => keys[name], _ => "keyword") with { Exclusive = true }
                : null;

        // With no target yet, the keys of what the names around hold come before the others.
        var names = NearestLocals(text, cursor, start).Select(l => l.Name).ToList();
        if (names.Count == 0) return null;
        var near = new Dictionary<string, string>();
        foreach (var held in TypesWritten(text, list, names))
            if (held is not null && KeysOf(text, held) is { } found)
                foreach (var (key, detail) in found)
                    near.TryAdd(key, detail);
        if (near.Count == 0) return null;

        var others = Keywords(text, start, cursor);
        var all = near.Keys.Concat(others.Items).ToList();
        return Matching(start, typed, all,
            name => near.GetValueOrDefault(name) ?? (others.Items.ToList().IndexOf(name) is var i and >= 0 ? others.Detail(i) : null),
            _ => "keyword", name => near.ContainsKey(name) ? 0 : 1);
    }

    // The keys that can be read from a value of the type, each with what it is; null if the type does not say.
    private Dictionary<string, string>? KeysOf(string text, TypeExpr type, int depth = 0)
    {
        if (depth > MaxTypeDepth) return null;
        var held = Mismatch.Held(type);
        var keys = new Dictionary<string, string>();
        if (held is RecordStaticType record)
        {
            foreach (var field in record.Fields) keys.TryAdd(":" + field.Name, "field of " + record.Name);
            return keys;
        }

        if (held.Declared is { Definition.Kind: not TypeDefKind.Choice } use)
        {
            foreach (var one in use.CaseName is null ? use.Definition.Cases : [use.Case!])
            foreach (var field in one.Fields)
                keys.TryAdd(":" + field.Name, "field of " + one.Name);
            return keys;
        }

        switch (Expanded(text, held))
        {
            case ShapeType shape:
                foreach (var entry in shape.Entries) keys.TryAdd(":" + entry.Key, entry.Type.ToString());
                return keys;
            case UnionType union:
                foreach (var choice in union.Choices.Where(c => !c.Equals(TypeExpr.Nil)))
                {
                    if (KeysOf(text, choice, depth + 1) is not { } found) return null;
                    foreach (var (key, detail) in found) keys.TryAdd(key, detail);
                }

                return keys;
            case RecordStaticType or { Declared: not null } when !ReferenceEquals(Expanded(text, held), held):
                return KeysOf(text, Expanded(text, held)!, depth + 1);
            default:
                return null;
        }
    }

    // Within match, case, = and not=: the cases or values that what is compared with can have.
    private Completions? Alternatives(string text, int start, int cursor, Node list)
    {
        var typed = text[start..cursor];
        // A pattern whose bracket has been typed: (match s (|
        var opened = list.Start == start - 1 && text[list.Start] == '(' && list.Parent is { Kind: NodeKind.List };
        var form = opened ? list.Parent! : list;
        if (form.Children is not [{ Kind: NodeKind.Atom } head, .. var arguments]) return null;
        var word = Evaluator.Unprefixed(Word(text, head));
        if (word is not ("match" or "case" or "=" or "not=") || !opened && start <= head.End) return null;

        var at = opened ? arguments.IndexOf(list) : arguments.Count(c => c.End <= start && c.Start < start);
        var isSlot = word switch
        {
            "match" => IsPattern(text, arguments, at),
            "case" => !opened && at % 2 == 1,
            _ => !opened
        };
        if (!isSlot) return null;

        var others = word is "match" or "case"
            ? arguments.Take(1)
            : arguments.Where((c, i) => i != at && c.Start != start);
        foreach (var other in others)
        {
            if (TypeWritten(text, form, Word(text, other)) is not { } type) continue;
            if (word == "match" && CasesOf(type) is { } cases)
                return Patterns(text, start, cursor, cases, arguments, opened);
            if (!opened && ValueHelp.Values(evaluator, text, Mismatch.Held(type)) is { } values
                && (typed.Length == 0 || typed[0] == ':'))
            {
                var used = word is "match" or "case"
                    ? arguments.Where((c, i) => c.Start != start && (word == "case" ? i % 2 == 1 : IsPattern(text, arguments, i)))
                        .Select(c => Word(text, c)).ToHashSet()
                    : [];
                var offered = ValueCompletions(start, typed, [.. values.Where(v => !used.Contains(v.Value.ToSyntax()))]);
                return offered.Items.Count > 0 ? offered : null;
            }
        }

        return null;
    }

    // Whether the argument at the index, after the value that is matched, is a pattern rather than a guard or a result.
    private static bool IsPattern(string text, List<Node> arguments, int index)
    {
        for (var i = 1; i <= index; i++)
        {
            if (i == index) return true;
            i++;
            if (i < arguments.Count && Word(text, arguments[i]) == ":when") i += 2;
        }

        return false;
    }

    private static IReadOnlyList<TypeCase>? CasesOf(TypeExpr type) =>
        Mismatch.Held(type).Declared is { Definition: { Kind: TypeDefKind.Sum } sum, CaseName: null } ? sum.Cases : null;

    private static Completions? Patterns(string text, int start, int cursor, IReadOnlyList<TypeCase> cases,
        List<Node> arguments, bool opened)
    {
        var matched = arguments.Where((c, i) => c.Start != start - 1 && c.Start != start && IsPattern(text, arguments, i))
            .Select(c => c.Kind == NodeKind.List && c.Children.Count > 0 ? Word(text, c.Children[0]) : Word(text, c))
            .ToHashSet();
        // Inside brackets that hold nothing else yet, the fields are written too.
        var rest = text.AsSpan(cursor).TrimStart();
        var bare = !opened || rest.Length == 0 || rest[0] == ')';
        var patterns = new Dictionary<string, string>();
        foreach (var one in cases.Where(c => !matched.Contains(c.Name)))
        {
            var inside = string.Join(' ', one.Fields.Select(f => f.Name).Prepend(one.Name));
            patterns[!opened ? $"({inside})" : bare ? inside : one.Name] = $"({inside})";
        }

        var typed = text[start..cursor];
        var found = Matching(start, typed, patterns.Keys, name => patterns[name], _ => "record-type");
        return found.Items.Count > 0 ? found with { Exclusive = true } : null;
    }

    // The names around the cursor, and those the text defines, whose types fit the parameter being written.
    private IReadOnlyList<string> FittingNames(string text, int start, int cursor)
    {
        if (text[start..cursor].AsSpan().IndexOfAny([':', '/', '.']) >= 0) return [];
        if (CompletionScope.Around(Syntax.Of(text), cursor) is not [.., { Kind: NodeKind.List } list]
            || list.Start == start - 1
            || Signatures.ParameterTypeAt(text, cursor) is not { } wanted
            || wanted is TypeVariable || wanted.Declared is null && wanted.ToString() is "Any" or "Object")
            return [];

        var names = NearestLocals(text, cursor, start).Select(l => l.Name)
            .Concat(Written(text, Syntax.Of(text), start, Forms).Where(w => w.Value.Kind == "value").Select(w => w.Key))
            .Distinct().ToList();
        if (names.Count == 0) return [];
        var types = TypesWritten(text, list, names);
        return [.. names.Where((_, i) => types[i] is { } held && Fits(held, wanted))];
    }

    private static bool Fits(TypeExpr held, TypeExpr wanted)
    {
        if (wanted.Declared is { } sum) return held.Declared?.Definition.Name == sum.Definition.Name;
        if (held.ToString() == "Any" && held.Declared is null) return false;
        return held.ToString() == wanted.ToString()
               || held.Declared?.Definition.Name == wanted.ToString()
               || TypeRules.Between(held, wanted) == Fit.Always;
    }
}
