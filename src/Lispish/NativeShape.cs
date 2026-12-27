namespace Lispish;

// Matches what is written against the parts of a native form, and says what is wrong with what does not fit.
internal sealed class NativeShape(
    string name, Func<(string Signature, string? Example)> written, IReadOnlyList<FormPart> formParts)
{
    public NativeShape(NativeForm form) : this(form.Name, () => (form.Signature, form.Example), form.Parts)
    {
    }

    public NativeWriting Match(List written, Environment scope)
    {
        var writing = new NativeWriting(null!, [], []) { Scope = scope };
        var match = Match(written, written.Rest, formParts, PartMatcher.ForForm(formParts), name, writing);
        return writing with { Match = match };
    }

    public EvalException UnknownClause(Symbol head, string meant) =>
        new($"{name}: unknown clause {head.Name}", head.Position)
        {
            Explain = _ => new Diagnostic("Unknown clause")
            {
                Primary = new Label(default, $"{name} has no {head.Name} clause"),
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
                if (item is List { IsEmpty: false, First: Symbol { Package: null } word }
                    && Suggest.Similar(word.Name, Clauses(parts)) is [var near, ..])
                    throw UnknownClause(word, near);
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
                    $"{name} takes one {part.Name} clause");

            if (part.Positional && part.Role == PartRole.Code) Suspect(written, item, parts, writing);
            seen.Add(part);
            if (part.Special == PartSpecial.Modified) Modified(written, item, part, writing);
            else if (part.StartsAgain) Tuples(written, item, part, found[part.Name].Nodes, writing);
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

    // Checks the bindings of an :in-turn part with modifiers: one pair or more, each of which modifiers may follow.
    private void Modified(List written, SExprBase item, FormPart part, NativeWriting writing)
    {
        var inside = part.Parts!;
        var value = inside[1].Name;
        var a = "aeiou".Contains(value[0]) ? "an" : "a";
        var modifiers = inside.Skip(2).Select(p => p.Name).ToList();
        var first = modifiers[0] == ":let" ? ":let [y x]" : $"{modifiers[0]} (pos? x)";

        // A list that was written is refused as one is anywhere names are bound, with the vector it should be.
        if (item is not VectorValue vector)
        {
            BindingList.Of(item, name);
            throw Unbound(written, item, "the bindings are written in a vector",
                $"Write them in square brackets, as in ({name} [x items] x).");
        }

        var items = vector.Items;
        if (items.Length == 0)
            throw Unbound(written, item, "there is nothing to go through",
                $"Give a name and {a} {value}, as in ({name} [x items] x).");
        if (items[0] is KeywordValue early)
            throw Unbound(written, item, $"{early.ToSyntax()} has no name and {value} before it",
                $"Start with a name and {a} {value}, as in ({name} [x items {first}] x).");

        for (var i = 0; i < items.Length; i += 2)
        {
            var next = items[i];
            var keyword = next is KeywordValue said ? said.ToSyntax() : null;
            if (next is KeywordValue unknown && !modifiers.Contains(keyword!))
                throw UnknownModifier(written, item, unknown, modifiers);
            if (i + 1 == items.Length)
                throw keyword is not null
                    ? Unbound(written, item, $"{keyword} has nothing after it",
                        $"Write what goes with it, as in ({name} [x items {first}] x).")
                    : Unbound(written, item, $"{next.ToSyntax()} has no {value} after it",
                        $"Give each name {a} {value}, as in ({name} [x items] x).");

            if (keyword is null) Bound(written, next, writing);
            else if (keyword == ":let")
            {
                if (items[i + 1] is not VectorValue lets)
                    throw Unbound(written, item, ":let takes a vector of names and values",
                        $"Write it in square brackets, as in ({name} [x items :let [y (inc x)]] y).");
                Tuples(written, lets, inside.First(p => p.Name == keyword), [], writing);
            }
        }
    }

    private EvalException UnknownModifier(
        List written, SExprBase bindings, KeywordValue unknown, System.Collections.Generic.List<string> modifiers)
    {
        var word = unknown.ToSyntax();
        var near = Suggest.Similar(word, modifiers);
        var hint = Suggest.DidYouMean(near) ?? (modifiers is [var only]
            ? $"The modifier is {only}."
            : $"The modifiers are {string.Join(", ", modifiers[..^1])} and {modifiers[^1]}.");
        return Unbound(written, bindings, $"{word} is not a modifier", hint,
            () => FixEdits.Renames(unknown.Position, word, near));
    }

    // A name, or a pattern that takes a value apart. Code that was built rather than written may give a list for one.
    private void Bound(List written, SExprBase item, NativeWriting writing)
    {
        if (item is List) BindingList.Of(item, name);
        else if (item is Symbol { Package: null } bound) Evaluator.RequireBindable(bound, writing.Scope);
        else if (!Destructuring.IsPattern(item))
            throw Wrong(written, item, "Wrong part", $"expected a name to bind, got {item.ToSyntax()}",
                "this is not a name");
    }

    private EvalException Unbound(
        List written, SExprBase at, string message, string hint, Func<IReadOnlyList<Fix>>? fixes = null)
    {
        var position = at.Position.IsKnown ? at.Position : written.Position;
        return new EvalException($"{name}: {message}", position)
        {
            Explain = _ => new Diagnostic("Wrong binding")
            {
                Primary = new Label(default, message), Hint = hint, Fixes = fixes?.Invoke() ?? []
            }
        };
    }

    private List AsList(List written, SExprBase item, FormPart part) =>
        BindingList.BoundGroup(part, item, name)
        ?? throw Wrong(written, item, "Wrong part", $"{part.Name} is a {Kind(part)}, not {item.ToSyntax()}",
            $"this is not a {Kind(part)}, as {Written(part)} is");

    private static string Kind(FormPart part) => part.IsVector ? "vector" : "list";

    private NativeNode Node(List written, SExprBase item, FormPart part, NativeWriting writing)
    {
        if (part.Parts is { } inside)
        {
            var list = AsList(written, item, part);
            var clause = part.Placement == PartPlacement.Clause;
            var (matcher, _) = PartMatcher.ForGroup(part);
            return new NativeNode(part, item,
                Match(list, clause ? list.Rest : list, inside, matcher, clause || part.Shown is not null ? part.Name : $"the {part.Name}",
                    writing), -1);
        }

        if (part.Special == PartSpecial.Literal && !IsLiteral(part.Name, item))
            throw Wrong(written, item, "Wrong part", $"expected {part.Name}, got {item.ToSyntax()}",
                $"{part.Name} goes here");

        if (part.Special == PartSpecial.NameList) Names(written, item, writing);
        else if (part.Role == PartRole.Binds && !(part.Special == PartSpecial.Pattern && Destructuring.IsPattern(item)))
        {
            if (item is not Symbol { Package: null } bound)
                throw Wrong(written, item, "Wrong part", $"expected a name to bind, got {item.ToSyntax()}",
                    "this is not a name");
            Evaluator.RequireBindable(bound, writing.Scope);
        }

        if (part.Role != PartRole.Value) return new NativeNode(part, item, null, -1);
        var node = new NativeNode(part, item, null, writing.Values.Count);
        writing.Values.Add(node);
        return node;
    }

    private static bool IsLiteral(string word, SExprBase item) => item switch
    {
        Symbol symbol => symbol.Name == word,
        KeywordValue keyword => word[0] == ':' && word.AsSpan(1).SequenceEqual(keyword.Name),
        _ => false
    };

    // A name, or a list of them, which may take a list apart, as the parameters of a function are written.
    private void Names(List written, SExprBase item, NativeWriting writing)
    {
        if (item is Symbol { Package: null } bound)
        {
            if (bound.Name is not ['&', ..]) Evaluator.RequireBindable(bound, writing.Scope);
        }
        else if (BindingList.Of(item, name) is { } list)
            foreach (var each in list) Names(list, each, writing);
        else
            throw Wrong(written, item, "Wrong part", $"expected a name to bind, got {item.ToSyntax()}",
                "this is not a name");
    }

    // A call of a name that is nearly a clause's, and is written nowhere else in the form, so is not bound in it. It is
    // only an error if nothing outside has the name either, which is checked when the form is.
    private static void Suspect(List written, SExprBase item, IReadOnlyList<FormPart> parts, NativeWriting writing)
    {
        if (item is not List { IsEmpty: false, First: Symbol { Package: null } head } || head.Name.Contains('.')) return;
        var any = false;
        for (var i = 0; i < parts.Count && !any; i++) any = parts[i].Placement == PartPlacement.Clause;
        if (!any) return;
        var clauses = Clauses(parts);
        if (Suggest.Similar(head.Name, clauses) is [var meant, ..] && Times(written, head.Name) == 1)
            writing.Suspects.Add((head, meant));
    }

    private static System.Collections.Generic.List<string> Clauses(IReadOnlyList<FormPart> parts) =>
        parts.Where(p => p.Placement == PartPlacement.Clause).Select(p => p.Name).ToList();

    private static int Times(SExprBase code, string name) => code switch
    {
        Symbol symbol => symbol.Name == name ? 1 : 0,
        List list => list.Sum(item => Times(item, name)),
        VectorValue vector => vector.Items.Sum(item => Times(item, name)),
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

    // A macro's group is named as it is written.
    private static string Written(FormPart group) =>
        group.Shown ?? NativeSignature.Render(group with { Optional = false });

    private EvalException UnknownOption(List written, KeywordValue unknown, IReadOnlyList<FormPart> parts)
    {
        var at = unknown.Position.IsKnown ? unknown.Position : written.Position;
        var word = unknown.ToSyntax();
        var options = parts.Where(p => p.Placement == PartPlacement.Option).Select(p => p.Name).ToList();
        return new EvalException($"{name}: unknown option {word}", at)
        {
            Explain = _ => Evaluator.UnknownOption(name, word, options, at)
        };
    }

    // At is what is underlined: an item, or else the whole of the list it is missing from.
    private EvalException Wrong(List whole, SExprBase? at, string title, string message, string label)
    {
        var position = at is { Position.IsKnown: true } ? at.Position : whole.Position;
        return new EvalException($"{name}: {message}", position)
        {
            Explain = _ =>
            {
                var (signature, example) = written();
                return Evaluator.WrittenAs(title, name, signature,
                    new Label(default, label), example is null ? null : $"For example: {example}");
            }
        };
    }
}
