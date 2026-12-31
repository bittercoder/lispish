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
                var marker = target.Children.FindIndex(c => Word(c) == ":type");
                return marker > 0 && marker + 1 < target.Children.Count ? Written(Word(target.Children[marker + 1])) : null;
            case NodeKind.List:
                return Signatures.ParameterTypeAt(text, node.Start);
            default:
                return null;
        }

        static TypeExpr? Written(string type)
        {
            try
            {
                return Parser.ParseAll(type) is [var one] ? TypeSyntax.Read(one) : null;
            }
            catch (Exception e) when (e is ParseException or EvalException)
            {
                return null;
            }
        }
    }

    // A type by what it stands for, without the nil, bound or test that it may have.
    private TypeExpr? Expanded(string text, TypeExpr? type, int depth = 0) => depth > MaxTypeDepth ? null : type switch
    {
        UnionType { Choices: [var one, var other] } when other.Equals(TypeExpr.Nil) => Expanded(text, one, depth + 1),
        UnionType { Choices: [var nil, var one] } when nil.Equals(TypeExpr.Nil) => Expanded(text, one, depth + 1),
        BoundedType bounded => Expanded(text, bounded.Type, depth + 1),
        WhereType where => Expanded(text, where.Type, depth + 1),
        NamedType { Arguments.Count: 0 } named when BuiltInType.Named(named.Name) is null =>
            Expanded(text, TextTypes.Alias(text, named.Name) ?? evaluator.AliasInSession(named.Name), depth + 1) ?? named,
        _ => type
    };

    // The keys of the shapes that the text and the session declare, each with the name that has the shape.
    private IEnumerable<(string Owner, string Key)> ShapeKeysWritten(string text, Syntax syntax)
    {
        var found = TextTypes.Aliases(text).Concat(evaluator.AliasedInSession()).ToList();
        Gather(syntax.Top);
        return found.SelectMany(f => Keys(f.Type, 0).Select(key => (f.Name, key)));

        void Gather(IEnumerable<Node> nodes)
        {
            foreach (var node in nodes.Where(n => n.IsContainer))
            {
                var parts = node.Children;
                var marker = node.Kind == NodeKind.List ? parts.FindIndex(c => text[c.Start..c.End] == ":type") : -1;
                if (marker > 0 && marker + 1 < parts.Count)
                {
                    try
                    {
                        var type = Parser.ParseAll(text[parts[marker + 1].Start..parts[marker + 1].End]);
                        if (type is [var one]) found.Add((text[parts[0].Start..parts[0].End], TypeSyntax.Read(one)));
                    }
                    catch (Exception e) when (e is ParseException or EvalException)
                    {
                        // A type that is half written has no keys yet.
                    }
                }

                Gather(parts);
            }
        }

        static IEnumerable<string> Keys(TypeExpr type, int depth) => depth > MaxTypeDepth ? [] : type switch
        {
            ShapeType shape => shape.Entries.SelectMany(e => Keys(e.Type, depth + 1).Prepend(e.Key)),
            NamedType named => named.Arguments.SelectMany(a => Keys(a, depth + 1)),
            UnionType union => union.Choices.SelectMany(c => Keys(c, depth + 1)),
            _ => []
        };
    }
}
