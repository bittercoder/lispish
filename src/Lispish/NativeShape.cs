namespace Lispish;

// Matches what is written against the parts of a native form, and says what is wrong with what does not fit.
internal sealed class NativeShape(NativeForm form)
{
    public NativeWriting Match(List written, Environment scope)
    {
        var writing = new NativeWriting(null!, [], []) { Scope = scope };
        var match = Match(written, written.Rest, form.Parts, PartMatcher.ForForm(form.Parts), form.Name, writing);
        return writing with { Match = match };
    }

    public EvalException UnknownClause(Symbol head, string meant) =>
        new($"{form.Name}: unknown clause {head.Name}", head.Position)
        {
            Explain = _ => new Diagnostic("Unknown clause")
            {
                Primary = new Label(default, $"{form.Name} has no {head.Name} clause"),
                Hint = Suggest.DidYouMean([meant]),
                Fixes = FixEdits.Renames(head.Position, head.Name, [meant])
            }
        };

    private NativeMatch Match(List written, List items, IReadOnlyList<FormPart> parts, PartMatcher matcher,
        string what, NativeWriting writing)
    {
        var found = Nothing(parts);
        var seen = new HashSet<FormPart>(ReferenceEqualityComparer.Instance);
        FormPart? option = null; // the option whose keyword has just been met

        for (var rest = items; !rest.IsEmpty; rest = rest.Rest)
        {
            var item = rest.First;
            var part = matcher.Next(item);

            if (part == PartMatcher.Beyond)
            {
                if (matcher.Option is { } named)
                {
                    option = named;
                    if (rest.Rest.IsEmpty)
                        throw Wrong(written, item, "Missing part", $"{named.Name} has no value after it",
                            "nothing is written after this");
                    if (!named.Repeats && found[named.Name].Nodes.Count > 0)
                        throw Wrong(written, item, "Too many parts", $"{named.Name} is given twice",
                            $"{named.Name} is already given");
                    continue;
                }

                if (item is KeywordValue unknown && HasOptions(parts)) throw UnknownOption(written, unknown, parts);
                throw Wrong(written, item, "Too many parts", $"{item.ToSyntax()} is one more than {what} takes",
                    $"this is one more than {what} takes");
            }

            // A keyword among code, with more after it, does nothing, so it is a misspelled option.
            if (option is null && part.Role == PartRole.Code && item is KeywordValue stray && !rest.Rest.IsEmpty
                && HasOptions(parts))
                throw UnknownOption(written, stray, parts);
            option = null;

            if (part.Placement == PartPlacement.Clause && !part.Repeats && seen.Contains(part))
                throw Wrong(written, item, "Too many parts", $"there is more than one {part.Name} clause",
                    $"{form.Name} takes one {part.Name} clause");

            if (part.Positional && part.Role == PartRole.Code) Suspect(written, item, parts, writing);
            seen.Add(part);
            if (part.StartsAgain) Tuples(written, item, part, found[part.Name].Nodes, writing);
            else found[part.Name].Nodes.Add(Node(written, item, part, writing));
        }

        foreach (var part in parts)
            if (!part.Optional && !seen.Contains(part))
                throw Wrong(written, items.IsEmpty ? written : null, "Missing part",
                    $"{Shown(part)} is missing from {what}", $"{Shown(part)} is missing from {what}");

        return new NativeMatch(found);
    }

    private static Dictionary<string, PartFound> Nothing(IReadOnlyList<FormPart> parts) =>
        parts.ToDictionary(p => p.Name, p => new PartFound(p, []));

    // A list in which the parts start again, each time round of them a match of its own.
    private void Tuples(List written, SExprBase item, FormPart part, List<NativeNode> nodes, NativeWriting writing)
    {
        var list = AsList(written, item, part);
        var inside = part.Parts!;
        if (list.Count % inside.Count != 0)
        {
            var missing = inside[list.Count % inside.Count].Name;
            throw Wrong(list, list[list.Count - 1], "Missing part", $"{missing} is missing from the last of {part.Name}",
                $"{missing} is missing after this");
        }

        var (matcher, _) = PartMatcher.ForGroup(part);
        var found = Nothing(inside);
        var index = 0;
        foreach (var each in list)
        {
            var next = matcher.Next(each);
            found[next.Name].Nodes.Add(Node(list, each, next, writing));
            if (++index % inside.Count != 0) continue;
            nodes.Add(new NativeNode(part, each, new NativeMatch(found), -1));
            found = Nothing(inside);
        }
    }

    private List AsList(List written, SExprBase item, FormPart part) => item as List
        ?? throw Wrong(written, item, "Wrong part", $"{part.Name} is a list, not {item.ToSyntax()}",
            $"this is not a list, as {Written(part)} is");

    private NativeNode Node(List written, SExprBase item, FormPart part, NativeWriting writing)
    {
        if (part.Parts is { } inside)
        {
            var list = AsList(written, item, part);
            var clause = part.Placement == PartPlacement.Clause;
            var (matcher, _) = PartMatcher.ForGroup(part);
            return new NativeNode(part, item,
                Match(list, clause ? list.Rest : list, inside, matcher, clause ? part.Name : $"the {part.Name}",
                    writing), -1);
        }

        if (part.Role == PartRole.Binds)
        {
            if (item is not Symbol { Package: null } name)
                throw Wrong(written, item, "Wrong part", $"expected a name to bind, got {item.ToSyntax()}",
                    "this is not a name");
            Evaluator.RequireBindable(name, writing.Scope);
        }

        if (part.Role != PartRole.Value) return new NativeNode(part, item, null, -1);
        var node = new NativeNode(part, item, null, writing.Values.Count);
        writing.Values.Add(node);
        return node;
    }

    // A call of a name that is nearly a clause's, and is written nowhere else in the form, so is not bound in it. It is
    // only an error if nothing outside has the name either, which is checked when the form is.
    private static void Suspect(List written, SExprBase item, IReadOnlyList<FormPart> parts, NativeWriting writing)
    {
        if (item is not List { IsEmpty: false, First: Symbol { Package: null } head } || head.Name.Contains('.')) return;
        var clauses = parts.Where(p => p.Placement == PartPlacement.Clause).Select(p => p.Name).ToList();
        if (clauses.Count == 0) return;
        if (Suggest.Similar(head.Name, clauses) is [var meant, ..] && Times(written, head.Name) == 1)
            writing.Suspects.Add((head, meant));
    }

    private static int Times(SExprBase code, string name) => code switch
    {
        Symbol symbol => symbol.Name == name ? 1 : 0,
        List list => list.Sum(item => Times(item, name)),
        _ => 0
    };

    private static bool HasOptions(IReadOnlyList<FormPart> parts) =>
        parts.Any(p => p.Placement == PartPlacement.Option);

    // A group has a name for errors to call it by, and is written as its parts.
    private static string Shown(FormPart part) =>
        part.Placement switch
        {
            PartPlacement.Clause => $"the {part.Name} clause",
            PartPlacement.Option => $"the {part.Name} option",
            _ => part.Parts is null ? part.Name : Written(part)
        };

    private static string Written(FormPart group) => NativeSignature.Render(group with { Optional = false });

    private EvalException UnknownOption(List written, KeywordValue unknown, IReadOnlyList<FormPart> parts)
    {
        var at = unknown.Position.IsKnown ? unknown.Position : written.Position;
        var word = unknown.ToSyntax();
        var options = parts.Where(p => p.Placement == PartPlacement.Option).Select(p => p.Name).ToList();
        return new EvalException($"{form.Name}: unknown option {word}", at)
        {
            Explain = _ => Evaluator.UnknownOption(form.Name, word, options, at)
        };
    }

    // At is what is underlined: an item, or else the whole of the list it is missing from.
    private EvalException Wrong(List written, SExprBase? at, string title, string message, string label)
    {
        var position = at is { Position.IsKnown: true } ? at.Position : written.Position;
        return new EvalException($"{form.Name}: {message}", position)
        {
            Explain = _ => Evaluator.WrittenAs(title, form.Name, form.Signature,
                new Label(default, label), $"For example: {form.Example}")
        };
    }
}
