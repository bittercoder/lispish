using System.Text.RegularExpressions;

namespace Lispish.Rewrite;

/// <summary>A place that the tool could not be sure of.</summary>
internal sealed record Note(int Offset, string Message);

internal sealed record Rewritten(string Text, IReadOnlyList<Edit> Edits, IReadOnlyList<Note> Notes);

internal sealed partial class Rewriter
{
    private static readonly HashSet<string> OldNames = ["define", "define-async", "lambda", "async-lambda", "=>"];
    private static readonly HashSet<string> NewNames = ["def", "defn", "defn-async", "fn", "fn-async"];
    private static readonly HashSet<string> TakesCode = ["eval", "macroexpand", "macroexpand-1", "macroexpand-all", "awaits?"];

    private readonly List<Note> _notes = [];
    private readonly string _code;
    private readonly List<Edit> _edits = [];
    private readonly IReadOnlyList<Span> _comments;

    private readonly Options _options;
    private readonly bool _commonLisp;

    private Rewriter(string code, IReadOnlyList<Span> comments, Options options, bool commonLisp) =>
        (_code, _comments, _options, _commonLisp) = (code, comments, options, commonLisp);

    public static Rewritten Rewrite(
        string code, Options? options = null, bool commonLisp = false, bool partial = false)
    {
        var nodes = Reader.Read(code, out var comments, partial);
        var rewriter = new Rewriter(code, comments, options ?? Options.All, commonLisp || nodes.Any(RequiresCommonLisp));
        foreach (var node in nodes)
        {
            if (!rewriter._commonLisp) rewriter.ReaderSyntax(node);
            rewriter.Walk(node);
        }

        rewriter.ReportProse(nodes);
        rewriter.ReportCommonLispInput(nodes);

        var edits = Indentation.Apply(code, nodes, comments, rewriter._edits);
        return new Rewritten(Edits.Apply(code, edits), edits, [.. rewriter._notes.OrderBy(n => n.Offset)]);
    }

    public static bool RequiresCommonLisp(Node node) =>
        node.Head?.Word == "require" && node.Children.Count > 1
        && node.Children[1].Text.Trim('"') == "lispish.common-lisp";

    private void Walk(Node node)
    {
        if (node.Head?.Word is { } word) Form(node, word);
        else if (node.Text == "'") Data(node.Children[0]);
        else
        {
            if (node.Word is { } name) Name(node, name);
            foreach (var child in node.Children) Walk(child);
        }
    }

    private void Name(Node node, string name)
    {
        if (OldNames.Contains(name)) Unsure(node, $"{name} is an old name, used other than to call it");
        if (NewNames.Contains(name)) Unsure(node, $"{name} is a new name, used here as an ordinary one");
        if (!_commonLisp && (name[0] is '~' or '@' or '\\' || ArraySuffix().Replace(name, "").AsSpan().ContainsAny('[', ']')))
            Unsure(node, "there is already [ ], ~, @ or \\ here, which now means something: check it");
    }

    // Quoted data is left as it is written, as it need not be code.
    private void Data(Node node, bool reported = false)
    {
        if (!reported && (LooksLikeOldForm(node) || node.Word is { } word && OldNames.Contains(word)))
        {
            Unsure(node, "old form in quoted data, left as it is");
            reported = true;
        }

        if (node.Prefix is "," or ",@") Walk(node.Children[0]);
        else
            foreach (var child in node.Children)
                Data(child, reported);
    }

    private static bool LooksLikeOldForm(Node node) =>
        node.Head?.Word is { } word
        && (OldNames.Contains(word)
            || Forms.Table.TryGetValue(word, out var rule)
            && rule.Slot is Slot.Parameters or Slot.MacroParameters or Slot.Bindings or Slot.Fields);

    private void ReaderSyntax(Node node)
    {
        switch (node.Kind)
        {
            case NodeKind.Vector:
                Bracket(node, Category.Vectors, opening: 2);
                break;
            case NodeKind.Character:
                Add(node.Start, node.Start + 1, Category.Chars, "");
                break;
            case NodeKind.Prefix when node.Text is "," or ",@":
                Add(node.Start, node.Start + node.Text.Length, Category.Unquote, "~" + node.Text[1..]);
                break;
        }

        foreach (var child in node.Children) ReaderSyntax(child);
    }

    private void Form(Node node, string word)
    {
        var (prefix, name) = word.StartsWith("lisp/", StringComparison.Ordinal) ? ("lisp/", word[5..]) : ("", word);
        var from = 1;
        if (name is "quote" && node.Children.Count == 2)
        {
            Data(node.Children[1]);
            return;
        }

        if (TakesCode.Contains(name) && node.Children.Count > 1 && node.Children[1].Text == "'")
        {
            Walk(node.Children[1].Children[0]);
            from = 2;
        }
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
        else if (Forms.Table.TryGetValue(name, out var rule) && (!_commonLisp || name == "async-lambda"))
        {
            if (rule.NewName is not null) Rename(node.Head!, prefix + rule.NewName);
            Apply(rule, node);
            return;
        }

        for (var i = from; i < node.Children.Count; i++) Walk(node.Children[i]);
    }

    private void Apply(FormRule rule, Node form)
    {
        var items = form.Children;
        var at = rule.At < 0 ? items.Count + rule.At : rule.At;
        for (var i = 1; i < Math.Min(at, items.Count); i++) Walk(items[i]);
        if (at < 1 || at >= items.Count) return;
        switch (rule.Slot)
        {
            case Slot.MatchClauses:
                MatchClauses(items, at);
                return;
            case Slot.CaseClauses:
                CaseClauses(items, at);
                return;
        }

        var end = rule.Repeats ? items.Count : at + 1;
        for (var i = at; i < end; i++) At(rule.Slot, items[i]);
        for (var i = end; i < items.Count; i++) Walk(items[i]);
    }

    private void At(Slot slot, Node node)
    {
        switch (slot)
        {
            case Slot.Parameters:
                Parameters(node);
                break;
            case Slot.MacroParameters:
                Parameters(node, destructures: true);
                break;
            case Slot.Fields:
                Parameters(node, category: Category.Params);
                break;
            case Slot.Bindings:
                Bindings(node);
                break;
            case Slot.Member:
                Member(node);
                break;
            case Slot.Method:
                ParametersAt(node, 1);
                break;
            case Slot.UnionPart:
                if (Keyword(node) == ":members")
                    foreach (var member in node.Children.Skip(1))
                        Member(member);
                else Walk(node);
                break;
            case Slot.ServerClause:
                if (node.Head?.Word == "init") ParametersAt(node, 1);
                else Walk(node);
                break;
            case Slot.Endpoint:
                if (node.Head is { Word: { } verb } && !verb.StartsWith(':')) ParametersAt(node, 2);
                else Walk(node);
                break;
            case Slot.SelectClause:
                SelectClause(node);
                break;
            case Slot.Shape:
                Shape(node);
                break;
            default:
                Walk(node);
                break;
        }
    }

    // A list whose item at an index is a parameter list, and the rest code.
    private void ParametersAt(Node node, int index)
    {
        for (var i = 0; i < node.Children.Count; i++)
            if (i == index && node.Kind == NodeKind.List) Parameters(node.Children[i]);
            else Walk(node.Children[i]);
    }

    private static string? Keyword(Node node) => node.Head?.Word is { } word && word.StartsWith(':') ? word : null;

    private void Member(Node node)
    {
        if (node.Kind != NodeKind.List || node.Children.Count == 0)
        {
            Walk(node);
            return;
        }

        switch (node.Head!.Word)
        {
            case ":extends" or ":implements":
                foreach (var part in node.Children.Skip(2))
                    if (Keyword(part) == ":args") Walk(part);
                    else Member(part);
                break;
            case { } keyword when keyword.StartsWith(':'):
            case "field":
                Walk(node);
                break;
            case "property":
                Accessors(node, "get", "set", "init");
                break;
            case "event":
                Accessors(node, "add", "remove");
                break;
            case "method" or "static":
                ParametersAt(node, 2);
                break;
            default:
                if (node.Children.Count > 1 && node.Children[1].Kind == NodeKind.List) ParametersAt(node, 1);
                else Walk(node);
                break;
        }
    }

    private void Accessors(Node node, params string[] kinds)
    {
        foreach (var part in node.Children)
            if (part.Head?.Word is { } word && kinds.Contains(word)) ParametersAt(part, 1);
            else Walk(part);
    }

    private void SelectClause(Node node)
    {
        if (node.Kind != NodeKind.List || Keyword(node) is not null || node.Children.Count < 2)
        {
            Walk(node);
            return;
        }

        for (var i = 0; i < node.Children.Count; i++)
            if (i == 1 && node.Children[i].Kind == NodeKind.List) Bindings(node.Children[i]);
            else Walk(node.Children[i]);
    }

    private void MatchClauses(IReadOnlyList<Node> items, int from)
    {
        var i = from;
        while (i < items.Count)
        {
            // Spliced clauses are code, and a last form on its own is the after of a receive.
            if (IsSplice(items[i]) || i == items.Count - 1)
            {
                Walk(items[i++]);
                continue;
            }

            Pattern(items[i++]);
            if (items[i].Word == ":when" && i + 1 < items.Count)
            {
                Walk(items[i++]);
                Walk(items[i++]);
            }

            if (i < items.Count) Walk(items[i++]);
        }
    }

    private void CaseClauses(IReadOnlyList<Node> items, int from)
    {
        var i = from;
        while (i < items.Count)
        {
            if (IsSplice(items[i]) || i == items.Count - 1)
            {
                Walk(items[i++]);
                continue;
            }

            Pattern(items[i++]);
            Walk(items[i++]);
        }
    }

    private static bool IsSplice(Node node) => node.Prefix == ",@";

    // A pattern is data, but for a function written in it.
    private void Pattern(Node node)
    {
        if (node.Head?.Word is "lambda" or "async-lambda" or "=>" or "fn" or "fn-async") Walk(node);
        else if (node.Prefix is not null) Walk(node);
        else
            foreach (var child in node.Children)
                Pattern(child);
    }

    // The shape of a macro's call is data, but for its example.
    private void Shape(Node node)
    {
        if (node.Head?.Word == "shape" && node.Children.Any(c => c.Head?.Kind == NodeKind.List))
            Unsure(node, "a macro shape describes a binding list, which is not rewritten");

        if (Keyword(node) == ":example")
            foreach (var part in node.Children.Skip(1))
                Walk(part);
        else
            foreach (var child in node.Children)
                Shape(child);
    }

    private void Bindings(Node node)
    {
        if (node.Kind != NodeKind.List) Unsure(node, "bindings that are not written out");
        else
        {
            if (node.Children is [{ Kind: NodeKind.List }, ..])
                Unsure(node, "the bindings start with a list, as Common Lisp's do");
            Bracket(node, Category.Bindings);
        }

        foreach (var child in node.Kind == NodeKind.List ? node.Children : [node]) Walk(child);
    }

    private void Definition(Node node, string prefix, string name)
    {
        var target = node.Children[1];
        var function = target.Kind == NodeKind.List && target.Children.Count > 0;
        var newName = name == "define-async" ? "defn-async" : function ? "defn" : "def";
        if (name == "define-async" && !function) Unsure(node, "define-async of what is not a function");
        Rename(node.Head!, prefix + newName);
        if (function) Signature(node, target);
        else
        {
            if (target.Kind != NodeKind.Atom && target.Prefix != ",")
                Unsure(target, "what is defined is not written out");
            Walk(target);
        }
    }

    // (define (name parameter...) [doc] body...) becomes (defn name [doc] [parameter...] body...).
    private void Signature(Node form, Node signature)
    {
        var name = signature.Children[0];
        var parameters = signature.Children.Skip(1).ToList();
        if (name.Kind == NodeKind.List) Unsure(name, "what is defined is not written out");
        var close = signature.Closed ? signature.End - 1 : signature.End;
        var first = parameters.Count > 0 ? parameters[0].Start : close;
        Walk(name);
        if (!_options.Has(Category.Defs))
        {
            ParameterItems(parameters);
            return;
        }

        var (open, shut) = Brackets();
        Add(signature.Start, signature.Start + 1, Category.Defs, Touches(signature.Start) ? " " : "");

        var before = new List<Piece>();
        var doc = Docstring(form);
        if (doc is not null)
        {
            before.AddRange([new NewLine(form.Start), new Move(doc.Start, doc.End), new NewLine(form.Start)]);
            Remove(signature.End, doc);
        }

        var gap = _code.AsSpan(name.End, first - name.End).IsWhiteSpace();
        if (doc is null && parameters.Count == 0) before.Add(new Insert(" "));
        before.Add(new Insert(open));
        if (gap && (doc is not null || parameters.Count == 0))
            _edits.Add(new Edit(name.End, first, Category.Defs, before));
        else
        {
            if (doc is not null) _edits.Add(new Edit(name.End, name.End, Category.Defs, before[..^1]));
            Add(first, first, Category.Defs, open);
        }

        if (signature.Closed) Add(close, close + 1, Category.Defs, shut);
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
            var (open, shut) = Brackets();
            Add(parameters.Start, parameters.Start, Category.Defs, open);
            Add(parameters.End, parameters.End, Category.Defs, shut);
        }
        else Parameters(parameters);
    }

    private void Parameters(Node node, bool destructures = false, Category category = Category.Params)
    {
        if (node.Kind != NodeKind.List)
        {
            Unsure(node, "a parameter list that is not written out");
            Walk(node);
            return;
        }

        Bracket(node, category);
        ParameterItems(node.Children, destructures);
    }

    // A list among the parameters is a typed or defaulted one, or in a macro's, names that take an argument apart.
    private void ParameterItems(IEnumerable<Node> items, bool destructures = false)
    {
        var defaulted = false;
        foreach (var item in items)
        {
            defaulted |= item.Word is "&optional" or "&key";
            if (item.Kind != NodeKind.List) Walk(item);
            else if (destructures && !defaulted) Parameters(item, destructures: true);
            else
                foreach (var part in item.Children.Skip(1))
                    Walk(part);
        }
    }

    private void Unsure(Node node, string message) => _notes.Add(new Note(node.Start, message));

    private void ReportProse(IReadOnlyList<Node> nodes)
    {
        foreach (var comment in _comments)
            if (OldSyntax().IsMatch(_code.AsSpan(comment.Start, comment.End - comment.Start)))
                _notes.Add(new Note(comment.Start, "a comment has the old syntax"));
        foreach (var node in nodes.SelectMany(Descendants))
            if (node.Kind == NodeKind.String && OldSyntax().IsMatch(node.Text))
                Unsure(node, "a string has the old syntax");
    }

    private static IEnumerable<Node> Descendants(Node node) => node.Children.SelectMany(Descendants).Prepend(node);

    private void ReportCommonLispInput(IReadOnlyList<Node> nodes)
    {
        if (!nodes.Any(n => n.Head?.Word == "module" && n.Children.ElementAtOrDefault(1)?.Text == "lispish.common-lisp"))
            return;
        foreach (var macro in nodes.Where(n => n.Head?.Word == "defmacro" && n.Children.Count > 1))
            Unsure(macro, $"{macro.Children[1].Text} takes Common Lisp input, whose shapes are not converted");
    }

    [GeneratedRegex(@"\[,*\]")]
    private static partial Regex ArraySuffix();

    [GeneratedRegex(@"\((define|define-async|lambda|async-lambda|=>|let|when-let|if-let|doseq|dotimes|using|defmacro|defrecord)(?=[\s)])|#\(|#\\\S|,@")]
    internal static partial Regex OldSyntax();

    // What to put around a parameter list that is being written anew.
    private (string, string) Brackets() => _options.Has(Category.Params) ? ("[", "]") : ("(", ")");

    // Whether something that is not space or an opening bracket comes straight before, which [ would run on from.
    private bool Touches(int at) => at > 0 && !char.IsWhiteSpace(_code[at - 1]) && _code[at - 1] is not ('(' or '[' or '{' or '\'' or '`' or '~' or '@' or ',');

    private void Bracket(Node list, Category category, int opening = 1)
    {
        Add(list.Start, list.Start + opening, category, Touches(list.Start) ? " [" : "[");
        if (list.Closed) Add(list.End - 1, list.End, category, "]");
    }

    private void Rename(Node head, string name) => Add(head.Start, head.End, Category.Defs, name);

    private void Add(int start, int end, Category category, string text)
    {
        if (_options.Has(category)) _edits.Add(Edit.Replace(start, end, category, text));
    }
}
