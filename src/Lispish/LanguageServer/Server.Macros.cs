using System.Text;

namespace Lispish.LanguageServer;

/// <summary>
/// Sees through the user's macros whose expansion can be known without running anything: a <c>defmacro</c> whose whole body
/// is one quasiquoted template that unquotes only its own parameters. A call of such a macro is replaced, in a copy of the
/// document, by the template with the arguments written in, and the checks run on the copy. What they find inside an
/// argument is reported where the argument is written; what they find in the template is the macro's own matter and is not
/// reported. Any other macro (computed, quoting in its template, a docstring, defined twice) is not looked into.
/// </summary>
internal sealed partial class Server
{
    private const int MaxExpansionRounds = 8, MaxExpandedLength = 1 << 20;

    /// <summary>The document with the macros that can be followed expanded, and what that tells about the original.</summary>
    // Origins says of each character that a macro wrote where the call of the macro starts in the document, and of any
    // other that it has none.
    private sealed record Expansion(string Text, int[] Map, int[] Origins, FileInfo File, HashSet<string> Known, bool Unanalysable);

    private sealed record MacroTemplate(string Text, List<string> Parameters, string? Rest, Node Body);

    /// <summary>How many times macros were looked for in a document, which stays 0 while no file has a macro.</summary>
    internal int ExpansionRuns { get; private set; }

    /// <summary>The latest document with its macros expanded, or null if none could be.</summary>
    internal string? LastExpansion { get; private set; }

    private Expansion? ExpandMacros(FileInfo file, string text, Syntax syntax, SymbolResolver resolver)
    {
        // Nothing to see through, and no call that could be of a macro, when no file of the workspace defines one.
        if (!_workspace.Files.Any(f => f.DefinesMacro) && !file.DefinesMacro) return null;
        ExpansionRuns++;
        LastExpansion = null;
        var templates = new Dictionary<string, MacroTemplate?>();
        var syntaxes = new Dictionary<string, Syntax>();
        MacroTemplate? TemplateFor(string name)
        {
            if (!templates.TryGetValue(name, out var found))
                templates[name] = found = IsTyped(file, name) ? null : FindTemplate(file, name, syntaxes);
            return found;
        }

        var current = text;
        var map = Enumerable.Range(0, text.Length + 1).ToArray();
        var origins = Enumerable.Repeat(-1, text.Length + 1).ToArray();
        var changed = false;
        var failed = false;
        for (var round = 0; round < MaxExpansionRounds; round++)
        {
            var heads = new Dictionary<int, Node>();
            CollectCalls(syntax.Top, heads);
            var calls = new List<(Node Call, MacroTemplate Template)>();
            foreach (var use in resolver.Uses.Where(u => !u.IsLocal && !u.IsDeclaration && u.Kind == UseKind.Code))
                if (heads.TryGetValue(use.Range.Start, out var call) && TemplateFor(use.Name) is { } template && Fits(current, call, template))
                    calls.Add((call, template));
            var chosen = new List<(Node Call, MacroTemplate Template)>();
            foreach (var entry in calls.OrderBy(c => c.Call.Start))
                if (chosen.Count == 0 || entry.Call.Start >= chosen[^1].Call.End) chosen.Add(entry);
            if (chosen.Count == 0) break;

            var builder = new StringBuilder();
            var next = new List<int>();
            var made = new List<int>();
            void Copy(string source, int from, int to, int[]? mapping)
            {
                for (var i = from; i < to; i++)
                {
                    while (made.Count < builder.Length) made.Add(-1);
                    builder.Append(source[i]);
                    next.Add(mapping is null ? -1 : mapping[i]);
                    // What is copied from a template is given its origin once all of the call has been written.
                    made.Add(mapping is null ? -1 : origins[i]);
                }
            }

            var position = 0;
            foreach (var (call, template) in chosen)
            {
                Copy(current, position, call.Start, map);
                var written = builder.Length;
                Emit(template.Body, template, call, current, map, builder, next, Copy);
                var origin = origins[call.Start] >= 0 ? origins[call.Start] : map[call.Start];
                while (made.Count < builder.Length) made.Add(-1);
                for (var i = written; i < builder.Length; i++)
                    if (next[i] < 0) made[i] = origin;
                position = call.End;
            }

            Copy(current, position, current.Length, map);
            next.Add(-1);
            made.Add(-1);
            if (builder.Length > MaxExpandedLength) { failed = true; break; }
            current = builder.ToString();
            map = [.. next];
            origins = [.. made];
            changed = true;
            if (SymbolResolver.TryCreate(current, FormsFor(file)) is not { } created) { failed = true; break; }
            resolver = created;
            syntax = Syntax.Of(current);
        }

        // A top-level call of a user macro that was not followed may define any name, so none can be called undefined.
        var heads2 = new Dictionary<int, Node>();
        CollectCalls(syntax.Top, heads2, topOnly: true);
        var unanalysable = failed || resolver.Uses.Any(u => !u.IsLocal && !u.IsDeclaration && u.Kind == UseKind.Code
            && heads2.ContainsKey(u.Range.Start) && IsUserMacro(file, u.Name));
        if (!changed && !unanalysable) return null;
        LastExpansion = changed ? current : null;
        var expanded = file with { Text = current, Definitions = Definitions.Find(current, FormsFor(file)) };
        var known = new HashSet<string>(expanded.Definitions.Select(d => d.Name));
        known.UnionWith(ImportedNames(current, syntax.Top));
        known.UnionWith(ProtocolText.All(current, syntax).Keys);
        return new Expansion(current, map, origins, expanded, known, unanalysable);
    }

    // Whether a macro's shape says the types of its parts, so that its calls are judged as they are written.
    private bool IsTyped(FileInfo file, string name) => ProgramShape(file, name) is { Typing.TypesParts: true };

    // The shape that a macro of the program's declares, or null.
    private Evaluator.SpecialForm? ProgramShape(FileInfo file, string name) =>
        _crossFile.OriginOf(file, name) is { File.IsBuiltIn: false } origin
            ? MacroShapes.In(origin.File.Text).GetValueOrDefault(origin.Name)
            : null;

    // Every list whose first item is an atom, by where that atom starts.
    private static void CollectCalls(List<Node> nodes, Dictionary<int, Node> found, bool topOnly = false)
    {
        foreach (var node in nodes.Where(n => n.IsContainer))
        {
            if (node is { Head: { } head }) found[head.Start] = node;
            if (!topOnly) CollectCalls(node.Children, found);
        }
    }

    // The template of the one defmacro that a name means, if it can be followed.
    private MacroTemplate? FindTemplate(FileInfo file, string name, Dictionary<string, Syntax> syntaxes)
    {
        if (_crossFile.OriginOf(file, name) is not { File.IsBuiltIn: false } origin) return null;
        if (origin.File.Definitions.Where(d => d.Name == origin.Name && d.SymbolKind != 6).ToList() is not [{ Form: "defmacro" } definition]) return null;
        if (!syntaxes.TryGetValue(origin.File.Uri, out var syntax)) syntaxes[origin.File.Uri] = syntax = Syntax.Of(origin.File.Text);
        return syntax.Top.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start == definition.Start) is { } form
            ? TemplateOf(origin.File.Text, form)
            : null;
    }

    // (defmacro name (parameter... [& rest]) `template) where the template unquotes nothing but parameters.
    private static MacroTemplate? TemplateOf(string text, Node form)
    {
        // What it declares of its shape is not part of what it makes.
        var children = form.Children.Where((c, i) => i < 3 || !MacroShape.IsShapeDeclaration(text, c)).ToList();
        if (children.Count != 4 || children[2] is not { IsSequence: true } parameters
            || children[3] is not { Kind: NodeKind.List } body)
            return null;
        var readers = SourceReaders.Of(text);
        if (readers.PrefixBefore(body.Start) is not "`" || !readers.PrefixBefore(body.Start - 1).IsEmpty) return null;

        var names = new List<string>();
        string? rest = null;
        var items = parameters.Children;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Kind != NodeKind.Atom) return null;
            var word = Word(text, items[i]);
            if (word != "&")
            {
                names.Add(word);
                continue;
            }

            // & must be followed by exactly one name, the last.
            if (i != items.Count - 2 || items[i + 1].Kind != NodeKind.Atom) return null;
            rest = Word(text, items[i + 1]);
            break;
        }

        return Plain(text, body.Children, names, rest) ? new MacroTemplate(text, names, rest, body) : null;
    }

    // The sort of unquote that an atom of a template is: ~x is written with ~ before it and ~@x with ~@, which the
    // brackets-only syntax reads as one atom that starts with @.
    private enum Unquote { None, Value, Splice }

    private static Unquote UnquoteOf(string text, Node node)
    {
        var readers = SourceReaders.Of(text);
        if (node.Kind == NodeKind.Atom && text[node.Start] == '@' && readers.PrefixBefore(node.Start + 1) is "~@")
            return Unquote.Splice;
        return readers.PrefixBefore(node.Start) is "~" ? Unquote.Value : Unquote.None;
    }

    private static bool Plain(string text, List<Node> nodes, List<string> names, string? rest)
    {
        foreach (var node in nodes)
        {
            var readers = SourceReaders.Of(text);
            for (var at = node.Start; readers.PrefixBefore(at) is { IsEmpty: false } prefix; at -= prefix.Length)
                if (prefix is "'" or "`") return false;
            switch (UnquoteOf(text, node))
            {
                case Unquote.Value:
                    if (node.Kind != NodeKind.Atom || !names.Contains(Word(text, node))) return false;
                    continue;
                case Unquote.Splice:
                    if (Word(text, node)[1..] != rest) return false;
                    continue;
            }

            if (node.Kind == NodeKind.Atom && Word(text, node) is var atom && (atom.StartsWith('@') || atom.StartsWith('#') && !atom.StartsWith("#\\")))
                return false;
            if (node.IsContainer && (AfterHash(text, node) || !Plain(text, node.Children, names, rest))) return false;
        }

        return true;
    }

    // Whether a list is one such as #(...), whose # is not part of the node.
    private static bool AfterHash(string text, Node node) =>
        node.Kind == NodeKind.List && Highlighter.MarkerBefore(text, node.Start, SourceReaders.Of(text)).Length > 0;

    // Whether the call gives the macro the arguments it takes, each written plainly.
    private static bool Fits(string text, Node call, MacroTemplate template)
    {
        var arguments = call.Children.Skip(1).ToList();
        if (arguments.Count < template.Parameters.Count || template.Rest is null && arguments.Count != template.Parameters.Count) return false;
        if (HasSplice(text, call)) return false;
        var readers = SourceReaders.Of(text);
        return arguments.All(a => readers.PrefixBefore(a.Start).IsEmpty && (a.Start == 0 || text[a.Start - 1] != '#'));
    }

    // Writes the template with each unquoted parameter replaced by the text of its argument.
    private static void Emit(Node node, MacroTemplate template, Node call, string current, int[] map, StringBuilder builder,
        List<int> next, Action<string, int, int, int[]?> copy)
    {
        void Template(string value)
        {
            builder.Append(value);
            next.AddRange(Enumerable.Repeat(-1, value.Length));
        }

        void Argument(Node argument) => copy(current, argument.Start, argument.End, map);

        void Visit(Node n)
        {
            // A deref is no node, so it is copied from before the node, or before the node's unquote.
            var readers = SourceReaders.Of(template.Text);
            var end = readers.PrefixBefore(n.Start) is "~" ? n.Start - 1 : n.Start;
            var from = end;
            while (readers.PrefixBefore(from) is "@") from--;
            Template(template.Text[from..end]);

            switch (UnquoteOf(template.Text, n))
            {
                case Unquote.Splice:
                    var rest = call.Children.Skip(1 + template.Parameters.Count).ToList();
                    for (var i = 0; i < rest.Count; i++)
                    {
                        if (i > 0) Template(" ");
                        Argument(rest[i]);
                    }

                    return;
                case Unquote.Value:
                    Argument(call.Children[1 + template.Parameters.IndexOf(Word(template.Text, n))]);
                    return;
            }

            if (!n.IsContainer)
            {
                Template(Word(template.Text, n));
                return;
            }

            Template(template.Text[n.Start] == '#' ? "#{" : BracketPairs.OpenerText(template.Text[n.Start]));
            for (var i = 0; i < n.Children.Count; i++)
            {
                if (i > 0) Template(" ");
                Visit(n.Children[i]);
            }

            Template(BracketPairs.CloserOf(n.Kind).ToString());
        }

        Visit(node);
    }
}
