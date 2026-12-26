namespace Lispish.Rewrite;

internal sealed record Rewritten(string Text, IReadOnlyList<Edit> Edits);

internal sealed class Rewriter
{
    private readonly string _code;
    private readonly List<Edit> _edits = [];
    private readonly IReadOnlyList<Span> _comments;

    private Rewriter(string code, IReadOnlyList<Span> comments) => (_code, _comments) = (code, comments);

    public static Rewritten Rewrite(string code)
    {
        var nodes = Reader.Read(code, out var comments);
        var rewriter = new Rewriter(code, comments);
        foreach (var node in nodes) rewriter.Walk(node);
        return new Rewritten(Edits.Apply(code, rewriter._edits), rewriter._edits);
    }

    private void Walk(Node node)
    {
        if (node.Head?.Word is { } word) Form(node, word);
        else
            foreach (var child in node.Children)
                Walk(child);
    }

    private void Form(Node node, string word)
    {
        var (prefix, name) = word.StartsWith("lisp/", StringComparison.Ordinal) ? ("lisp/", word[5..]) : ("", word);
        var from = 1;
        if (name is "define" or "define-async" && node.Children.Count > 1)
        {
            Definition(node, prefix, name);
            from = 2;
        }
        else if (name is "=>" && node.Children.Count > 1)
        {
            Arrow(node, prefix);
            from = 2;
        }
        else if (Forms.Table.TryGetValue(name, out var rule))
        {
            if (rule.NewName is not null) Rename(node.Head!, prefix + rule.NewName);
            if (rule.At is { } at && at < node.Children.Count)
            {
                for (var i = 1; i < at; i++) Walk(node.Children[i]);
                Parameters(node.Children[at]);
                from = at + 1;
            }
        }

        for (var i = from; i < node.Children.Count; i++) Walk(node.Children[i]);
    }

    private void Definition(Node node, string prefix, string name)
    {
        var target = node.Children[1];
        var function = target.Kind == NodeKind.List && target.Children.Count > 0;
        var newName = name == "define-async" ? "defn-async" : function ? "defn" : "def";
        Rename(node.Head!, prefix + newName);
        if (function) Signature(node, target);
        else Walk(target);
    }

    // (define (name parameter...) [doc] body...) becomes (defn name [doc] [parameter...] body...).
    private void Signature(Node form, Node signature)
    {
        var name = signature.Children[0];
        var parameters = signature.Children.Skip(1).ToList();
        var close = signature.End - 1;
        var first = parameters.Count > 0 ? parameters[0].Start : close;
        Walk(name);
        Add(signature.Start, signature.Start + 1, Category.Defs, "");

        var before = new List<Piece>();
        var doc = Docstring(form);
        if (doc is not null)
        {
            before.AddRange([new NewLine(form.Start), new Move(doc.Start, doc.End), new NewLine(form.Start)]);
            Remove(signature.End, doc);
        }

        var gap = _code.AsSpan(name.End, first - name.End).IsWhiteSpace();
        if (doc is null && parameters.Count == 0) before.Add(new Insert(" "));
        before.Add(new Insert("["));
        if (gap && (doc is not null || parameters.Count == 0))
            _edits.Add(new Edit(name.End, first, Category.Defs, before));
        else
        {
            if (doc is not null) _edits.Add(new Edit(name.End, name.End, Category.Defs, before[..^1]));
            Add(first, first, Category.Params, "[");
        }

        Add(close, close + 1, Category.Params, "]");
        ParameterItems(parameters);
    }

    private static Node? Docstring(Node form) =>
        form.Children.Count > 3 && form.Children[2].Kind == NodeKind.String ? form.Children[2] : null;

    // Takes out a docstring that has moved, with the space before it, but no comment.
    private void Remove(int after, Node doc)
    {
        var from = _comments.LastOrDefault(c => c.Start >= after && c.End <= doc.Start).End;
        _edits.Add(new Edit(from == 0 ? after : from, doc.End, Category.Defs, []));
    }

    // (=> x body...) and (=> (a b) body...) are both fn.
    private void Arrow(Node node, string prefix)
    {
        var parameters = node.Children[1];
        Rename(node.Head!, prefix + "fn");
        if (parameters.Kind == NodeKind.Atom)
        {
            Add(parameters.Start, parameters.Start, Category.Defs, "[");
            Add(parameters.End, parameters.End, Category.Defs, "]");
        }
        else Parameters(parameters);
    }

    private void Parameters(Node node)
    {
        if (node.Kind != NodeKind.List)
        {
            Walk(node);
            return;
        }

        Bracket(node, Category.Params);
        ParameterItems(node.Children);
    }

    private void ParameterItems(IEnumerable<Node> items)
    {
        foreach (var item in items)
            if (item.Kind == NodeKind.List)
                foreach (var part in item.Children.Skip(1))
                    Walk(part);
            else
                Walk(item);
    }

    private void Bracket(Node list, Category category)
    {
        Add(list.Start, list.Start + 1, category, "[");
        Add(list.End - 1, list.End, category, "]");
    }

    private void Rename(Node head, string name) => Add(head.Start, head.End, Category.Defs, name);

    private void Add(int start, int end, Category category, string text) =>
        _edits.Add(Edit.Replace(start, end, category, text));
}
