using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>Folding and selection ranges, from the shape of the s-expressions, comments and strings.</summary>
internal sealed partial class Server
{
    private JsonNode? FoldingRanges(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var syntax = Syntax.Of(text);
        var result = new JsonArray();
        void Add(int start, int end, string? kind = null)
        {
            var (startLine, _) = index.PositionOf(start);
            var (endLine, _) = index.PositionOf(Math.Max(start, end - 1));
            if (endLine <= startLine) return;
            var range = new JsonObject { ["startLine"] = startLine, ["endLine"] = endLine };
            if (kind is not null) range["kind"] = kind;
            result.Add(range);
        }

        void Walk(IEnumerable<Node> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Kind != NodeKind.Atom) Add(node.Start, node.End);
                Walk(node.Children);
            }
        }

        Walk(syntax.Top);
        foreach (var comment in syntax.Comments.Where(c => c.IsBlock)) Add(comment.Start, comment.End, "comment");

        // Line comments on lines of their own, one after another.
        var run = syntax.Comments.Where(c => !c.IsBlock && text[(text.LastIndexOf('\n', Math.Max(c.Start - 1, 0)) + 1)..c.Start].All(char.IsWhiteSpace)).ToList();
        for (var i = 0; i < run.Count;)
        {
            var last = i;
            while (last + 1 < run.Count && index.PositionOf(run[last + 1].Start).Line == index.PositionOf(run[last].Start).Line + 1) last++;
            if (last > i) Add(run[i].Start, run[last].End, "comment");
            i = last + 1;
        }

        return result;
    }

    private JsonNode? SelectionRanges(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var syntax = Syntax.Of(text);
        var result = new JsonArray();
        foreach (var position in parameters!["positions"]!.AsArray())
        {
            var offset = index.Offset((int)position!["line"]!, (int)position["character"]!);
            var chain = new List<(int Start, int End)>(); // outermost first
            if (syntax.Comments.FirstOrDefault(c => c.Start <= offset && (offset < c.End || offset == c.End && !c.IsBlock)) is { } comment)
            {
                chain.Add((comment.Start, comment.End));
            }
            else
            {
                var level = syntax.Top;
                while (level.FirstOrDefault(n => n.Start <= offset && offset <= n.End) is { } node)
                {
                    chain.Add((node.Start, node.End));
                    if (node.Kind == NodeKind.List && node.Children.Count > 0 && node.Children.Any(c => c.Start <= offset && offset <= c.End))
                    {
                        var inner = (node.Children[0].Start, node.Children[^1].End);
                        if (inner.Start > node.Start && (inner.End < node.End || !node.Closed)) chain.Add(inner);
                    }

                    level = node.Children;
                }
            }

            if (chain.Count == 0) chain.Add((offset, offset));
            // Keep each range strictly inside the one outside it.
            var cleaned = new List<(int Start, int End)>();
            foreach (var range in chain.OrderBy(r => r.Start).ThenByDescending(r => r.End))
                if (cleaned.Count == 0 || cleaned[^1] != range) cleaned.Add(range);

            JsonObject? parent = null;
            foreach (var (start, end) in cleaned)
            {
                var next = new JsonObject { ["range"] = index.Range(start, end) };
                if (parent is not null) next["parent"] = parent;
                parent = next;
            }
            result.Add(parent);
        }

        return result;
    }
}
