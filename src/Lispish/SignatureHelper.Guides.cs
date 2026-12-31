namespace Lispish;

// The line for a cursor inside the brackets of a part that a guide says the shape of.
public sealed partial class SignatureHelper
{
    // Deep enough for a list in a clause in a clause.
    private const int Deepest = 4;

    /// <summary>What is said of the parts that have a syntax of their own.</summary>
    internal PartGuides Guides { get; init; } = PartGuides.Library;

    private SignatureLine? GuidedLine(string text, Syntax syntax, Node node, int cursor, IReadOnlySet<string> locals)
    {
        if (!node.IsContainer || !IsInside(node, cursor)) return null;

        // From the part of a call down to the node at the cursor.
        var path = new List<Node> { node };
        for (var call = node.Parent; call is not null && path.Count <= Deepest; path.Insert(0, call), call = call.Parent)
        {
            if (call is not { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } head, ..] }) continue;
            var name = text[head.Start..head.End];
            var guides = Guides.Of(name);
            // As for the hint at a part, the program's own function of the name has no guides.
            if (guides.Count == 0 || locals.Contains(name) || IsOwnInSession(name)
                || (DefinedIn(text, syntax, name) ?? Elsewhere?.Invoke(name, head.Start)) is not null)
                continue;
            if (Follow(text, name, call, guides, path, cursor) is { } line) return line;
        }

        return null;
    }

    private bool IsOwnInSession(string name) => Guides.OfTheLibrary && evaluator.SessionHasOwn(name);

    private SignatureLine? Follow(
        string text, string name, Node call, IReadOnlyList<PartGuide> guides, List<Node> path, int cursor)
    {
        var (guide, shape) = Matching(text, path[0], guides, () => WaysOf(text, call, name, null)
            .Select(way => WordAt(FormHelp.ShownOptions([.. way.Words]), text, call.Children.Skip(1), path[0].Start + 1))
            .ToList());
        var deeper = 1;
        for (; deeper < path.Count && shape is not null && shape != CallShape.ParameterList; deeper++)
        {
            var (words, around, place) = (shape.Words, path[deeper - 1], path[deeper].Start + 1);
            (guide, shape) = Matching(text, path[deeper], shape.Parts, () => [WordAt(words, text, around.Children, place)]);
        }

        if (guide is null || shape is null) return null;
        if (shape == CallShape.ParameterList)
        {
            // The list of parameters, and the one of them that the cursor may be inside.
            var list = path[deeper - 1];
            if (deeper == path.Count) return InAParameter(list, cursor) ? null : WholeList(text, list, cursor) with { Name = name };
            return deeper == path.Count - 1 && path[deeper].Kind == NodeKind.List
                ? OneParameter(text, path[deeper], cursor, name, Section(text, list, path[deeper].Start))
                : null;
        }

        // The shape is of the node at the cursor only if the path ends with it.
        var word = WordAt(shape.Words, text, path[^1].Children, cursor);
        var active = word is null ? -1 : shape.Words.ToList().IndexOf(word);
        var hint = shape.Parts.FirstOrDefault(p => p.Word == word)?.Hint ?? shape.Hint ?? guide.Hint;
        return Bracketed(shape.Open, shape.Words, shape.Close, active, path[^1].Start, hint) with { Name = name };
    }

    // The guide and shape of a part: one that starts with a word of its own wherever it is, else by the part's place.
    private static (PartGuide?, CallShape?) Matching(
        string text, Node part, IReadOnlyList<PartGuide> guides, Func<IReadOnlyList<string?>> words)
    {
        var open = text[part.Start];
        var first = part.Children is [{ Kind: NodeKind.Atom } head, ..] ? text[head.Start..head.End] : null;
        foreach (var guide in guides)
            if (guide.Shapes.FirstOrDefault(s => s.Open == open && s.Head is { } literal && literal == first) is { } found)
                return (guide, found);
        foreach (var word in words())
            if (guides.FirstOrDefault(g => g.Word == word) is { } guide
                && guide.Shapes.FirstOrDefault(s => s.Open == open && s.Head is null) is { } placed)
                return (guide, placed);
        return (null, null);
    }

    // The word of a signature or shape that the item at a place is written for.
    private static string? WordAt(IReadOnlyList<string> words, string text, IEnumerable<Node> items, int place)
    {
        var written = items.ToList();
        if (words is [.., "..."] && words.Count > 1) return RepeatedAt(words, text, written, place);
        var at = PlaceAt([.. words], text, written, place);
        // A last word such as [clause...] stands for any number of items too.
        var repeats = FormHelp.Repeats(words) || words is [.., var last] && last.EndsWith("...]", StringComparison.Ordinal);
        return words.Count == 0 || at >= words.Count && !repeats ? null : words[Math.Min(at, words.Count - 1)];
    }

    // The same where the words before "..." repeat, and options such as [:when test] may come between them.
    private static string RepeatedAt(IReadOnlyList<string> words, string text, List<Node> items, int place)
    {
        var turns = words.SkipLast(1).Where(w => !w.StartsWith("[:", StringComparison.Ordinal)).ToList();
        var taken = 0;
        for (var i = 0; i < items.Count && items[i].Start < place; i++)
        {
            var item = text[items[i].Start..items[i].End];
            // One that is still being typed is the option that it starts.
            var option = item.StartsWith(':')
                ? words.FirstOrDefault(w => w.StartsWith(items[i].End >= place ? $"[{item}" : $"[{item} ", StringComparison.Ordinal))
                : null;
            if (option is null)
            {
                if (items[i].End < place) taken++;
            }
            else if (items[i].End >= place || ++i == items.Count || items[i].End >= place) return option;
        }

        return turns[taken % turns.Count];
    }
}
