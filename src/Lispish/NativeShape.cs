namespace Lispish;

// Matches what is written against the parts of a native form, and says what is wrong with what does not fit.
internal sealed class NativeShape(NativeForm form)
{
    public NativeMatch Match(
        List written, List items, IReadOnlyList<FormPart> parts, string what, List<NativeNode> values)
    {
        var found = parts.ToDictionary(p => p.Name, _ => new List<NativeNode>());
        var matcher = PartMatcher.ForForm(parts);
        FormPart? option = null; // the option whose keyword has just been met
        var keyword = default(SExprBase);

        for (var rest = items; !rest.IsEmpty; rest = rest.Rest)
        {
            var item = rest.First;
            var part = matcher.Next(item);

            if (part == PartMatcher.Beyond)
            {
                if (item is KeywordValue written1 && parts.FirstOrDefault(p => Spells(p, written1)) is { } named)
                {
                    (option, keyword) = (named, item);
                    if (rest.Rest.IsEmpty)
                        throw Wrong(written, item, "Missing part", $"{named.Name} has no value after it",
                            "nothing is written after this");
                    if (found[named.Name].Count > 0)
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

            if (part.Placement == PartPlacement.Clause && !part.Repeats && found[part.Name].Count > 0)
                throw Wrong(written, item, "Too many parts", $"there is more than one {part.Name} clause",
                    $"{form.Name} takes one {part.Name} clause");

            found[part.Name].Add(Node(written, item, part, values));
        }

        foreach (var part in parts)
            if (!part.Optional && found[part.Name].Count == 0)
                throw Wrong(written, items.IsEmpty ? written : null, "Missing part",
                    $"{Shown(part)} is missing from {what}", $"{Shown(part)} is missing from {what}");

        return new NativeMatch(written, found);
    }

    private NativeNode Node(List written, SExprBase item, FormPart part, List<NativeNode> values)
    {
        if (part.Parts is { } inside)
        {
            if (item is not List list)
                throw Wrong(written, item, "Wrong part", $"{part.Name} is a list, not {item.ToSyntax()}",
                    $"this is not a list, as {Written(inside)} is");
            var clause = part.Placement == PartPlacement.Clause;
            return new NativeNode(part, item,
                Match(list, clause ? list.Rest : list, inside, clause ? part.Name : $"the {part.Name}", values), -1);
        }

        if (part.Role == PartRole.Binds)
        {
            if (item is not Symbol { Package: null } name)
                throw Wrong(written, item, "Wrong part", $"expected a name to bind, got {item.ToSyntax()}",
                    "this is not a name");
            Evaluator.RequireBindable(name);
        }

        if (part.Role is not (PartRole.Value or PartRole.Argument)) return new NativeNode(part, item, null, -1);
        var node = new NativeNode(part, item, null, values.Count);
        values.Add(node);
        return node;
    }

    private static bool Spells(FormPart part, KeywordValue keyword) =>
        part.Placement == PartPlacement.Option && part.Name == keyword.ToSyntax();

    private static bool HasOptions(IReadOnlyList<FormPart> parts) =>
        parts.Any(p => p.Placement == PartPlacement.Option);

    // A group has a name for errors to call it by, and is written as its parts.
    private static string Shown(FormPart part) =>
        part.Placement switch
        {
            PartPlacement.Clause => $"the {part.Name} clause",
            PartPlacement.Option => $"the {part.Name} option",
            _ => part.Parts is { } inside ? Written(inside) : part.Name
        };

    private static string Written(IReadOnlyList<FormPart> parts) =>
        $"({string.Join(' ', parts.Where(p => p.Positional).Select(p => p.Name))})";

    private EvalException UnknownOption(List written, KeywordValue unknown, IReadOnlyList<FormPart> parts)
    {
        var options = parts.Where(p => p.Placement == PartPlacement.Option).Select(p => p.Name).ToList();
        var near = Suggest.Similar(unknown.ToSyntax(), options);
        return Wrong(written, unknown, "Unknown option", $"unknown option {unknown.ToSyntax()}",
            $"{form.Name} has no {unknown.ToSyntax()} option",
            Suggest.DidYouMean(near) ?? $"It takes {Suggest.Join(options)}.");
    }

    // At is what is underlined: an item, or else the whole of the list it is missing from.
    private EvalException Wrong(List written, SExprBase? at, string title, string message, string label,
        string? hint = null)
    {
        var position = at is { Position.IsKnown: true } ? at.Position : written.Position;
        return new EvalException($"{form.Name}: {message}", position)
        {
            Explain = _ => new Diagnostic(title)
            {
                Primary = new Label(default, label),
                ExpectedIntro = $"{form.Name} is written:",
                Expected = form.Signature,
                Hint = hint ?? $"For example: {form.Example}"
            }
        };
    }
}
