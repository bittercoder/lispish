namespace Lispish;

// Completing the keys of a shape, from the type that is declared for what is being written.
public sealed partial class Completer
{
    private const int MaxTypeDepth = 16;

    // The keys that are still to be written in a map that is written where a shape is expected.
    private Completions? ShapeKeys(string text, int start, int cursor)
    {
        var typed = text[start..cursor];
        if (typed.Length > 0 && typed[0] != ':') return null;
        var map = Syntax.Of(text).Around(cursor);
        if (map is { Kind: NodeKind.Atom }) map = map.Parent;
        if (map is not { Kind: NodeKind.Braces }) return null;
        var before = map.Children.Where(c => c.Start < start && c.End <= start).ToList();
        if (before.Count % 2 != 0 || Expanded(text, ExpectedType(text, map, 0)) is not ShapeType shape) return null;

        var written = map.Children.Where(c => c.Start != start).Select(c => text[c.Start..c.End]).ToHashSet();
        var entries = shape.Entries.Where(e => !written.Contains(":" + e.Key) && (":" + e.Key).StartsWith(typed, StringComparison.Ordinal))
            .ToList();
        return new Completions(start, [.. entries.Select(e => ":" + e.Key)],
            [.. entries.Select(e => e.Optional ? $"(Optional {e.Type})" : e.Type.ToString())],
            [.. entries.Select(_ => "keyword")], Exclusive: true);
    }

    // The values that may be written for a key of a shape.
    private Completions? ShapeValues(string text, int start, int cursor)
    {
        var typed = text[start..cursor];
        if (typed.Length > 0 && typed[0] != ':') return null;
        var map = Syntax.Of(text).Around(cursor);
        if (map is { Kind: NodeKind.Atom }) map = map.Parent;
        if (map is not { Kind: NodeKind.Braces }) return null;
        var before = map.Children.Where(c => c.Start < start && c.End <= start).ToList();
        if (before.Count % 2 != 1 || Expanded(text, ExpectedType(text, map, 0)) is not ShapeType shape) return null;

        var key = text[before[^1].Start..before[^1].End];
        return shape.Entries.FirstOrDefault(e => ":" + e.Key == key)?.Type is { } type
               && ValueHelp.ValuesWritten(evaluator, text, type.ToString()) is { } values
            ? ValueCompletions(start, typed, values)
            : null;
    }

    // What is expected where a map or vector is written: as an argument, as a def's value, or within another of them.
    private TypeExpr? ExpectedType(string text, Node node, int depth)
    {
        if (depth > MaxTypeDepth || node.Parent is not { } parent) return null;
        var at = parent.Children.IndexOf(node);
        string Word(Node n) => text[n.Start..Math.Min(n.End, text.Length)];
        switch (parent.Kind)
        {
            case NodeKind.Braces when at % 2 == 1:
                return Expanded(text, ExpectedType(text, parent, depth + 1)) switch
                {
                    ShapeType shape => shape.Entries.FirstOrDefault(e => ":" + e.Key == Word(parent.Children[at - 1]))?.Type,
                    NamedType { Name: "Map", Arguments: [_, var held] } => held,
                    _ => null
                };
            case NodeKind.Vector:
                return Expanded(text, ExpectedType(text, parent, depth + 1)) switch
                {
                    TupleType tuple when at < tuple.Items.Count => tuple.Items[at],
                    NamedType { Arguments: [var item] } => item,
                    _ => null
                };
            case NodeKind.List when at == 2 && Word(parent.Children[0]) == "def" && parent.Children[1] is var target
                                    && target.Kind == NodeKind.List:
                return WrittenType(text, target);
            case NodeKind.List:
                return Signatures.ParameterTypeAt(text, node.Start);
            default:
                return null;
        }
    }

    // The type after the :type of a list, or null if there is none or it is half written.
    private static TypeExpr? WrittenType(string text, Node list, Func<Symbol, TypeExpr>? named = null)
    {
        var marker = list.Children.FindIndex(c => text[c.Start..c.End] == ":type");
        return marker < 1 || marker + 1 >= list.Children.Count
            ? null
            : ReadInText(text, list.Children[marker + 1], named ?? TextTypes.Named(text));
    }

    // The type that is written at a node, or null if it cannot be read.
    private static TypeExpr? ReadInText(string text, Node node, Func<Symbol, TypeExpr> named)
    {
        try
        {
            return Parser.ParseAll(text[node.Start..Math.Min(node.End, text.Length)]) is [var one]
                ? TypeSyntax.Read(one, named)
                : null;
        }
        catch (Exception e) when (e is ParseException or EvalException)
        {
            return null;
        }
    }

    // A type by what it stands for, without the nil, bound or test that it may have.
    private TypeExpr? Expanded(string text, TypeExpr? type, int depth = 0)
    {
        if (type is null || depth > MaxTypeDepth) return null;
        var held = Mismatch.Held(type);
        if (held is IntersectionType all)
            return Intersection.ShapeIn(Intersection.Again([.. all.All.Select(c => Expanded(text, c, depth + 1) ?? c)]))
                   ?? held;
        return held is NamedType { Arguments.Count: 0 } named && BuiltInType.Named(named.Name) is null
            ? Expanded(text, TextTypes.Alias(text, named.Name) ?? evaluator.AliasInSession(named.Name), depth + 1) ?? named
            : held;
    }

    // The keys of the shapes that the text and the session declare, each with the name that has the shape.
    private IEnumerable<(string Owner, string Key)> ShapeKeysWritten(string text, Syntax syntax)
    {
        var found = TextTypes.Aliases(text).Concat(evaluator.AliasedInSession()).ToList();
        var named = TextTypes.Named(text);
        Gather(syntax.Top);
        return found.SelectMany(f => Keys(f.Type, 0).Select(key => (f.Name, key)));

        void Gather(IEnumerable<Node> nodes)
        {
            foreach (var node in nodes.Where(n => n.IsContainer))
            {
                var parts = node.Children;
                if (node.Kind == NodeKind.List && WrittenType(text, node, named) is { } type)
                    found.Add((text[parts[0].Start..parts[0].End], type));

                Gather(parts);
            }
        }

        static IEnumerable<string> Keys(TypeExpr type, int depth) => depth > MaxTypeDepth ? [] : type switch
        {
            ShapeType shape => shape.Entries.SelectMany(e => Keys(e.Type, depth + 1).Prepend(e.Key)),
            GenericType generic => Keys(generic.Body, depth + 1),
            NamedType named => named.Arguments.SelectMany(a => Keys(a, depth + 1)),
            UnionType union => union.Choices.SelectMany(c => Keys(c, depth + 1)),
            IntersectionType all => all.All.SelectMany(c => Keys(c, depth + 1)),
            _ => []
        };
    }
}
