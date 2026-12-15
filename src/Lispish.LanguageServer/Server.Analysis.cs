using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>
/// Diagnostics beyond parse errors: undefined names, calls with the wrong number of arguments, and unused definitions.
/// Each check is conservative: where the meaning of a name or call depends on something not understood (a macro that
/// binds names, a class body, a file that cannot be found) it says nothing.
/// </summary>
internal sealed partial class Server
{
    private const int Warning = 2, Hint = 4, Unnecessary = 1;

    // Forms whose insides are not ordinary code: their names are members, fields, clauses or data.
    private static readonly HashSet<string> OpaqueHeads =
    [
        "defclass", "reify", "definterface", "defprotocol", "extend", "defmethod", "defrecord", "defexception", "defgeneric",
        "case", "$", "fstr", "check-arg", "import", "load", "reflect", "require", "module"
    ];

    // Macros that the resolver understands, so what is inside them is ordinary code.
    private static readonly HashSet<string> UnderstoodMacros =
        ["when", "unless", "->", "->>", "=>", "doto", "dotimes", "define-async", "if-let", "when-let", "doseq"];

    // Forms whose list arguments are clauses or steps, not calls as written.
    private static readonly HashSet<string> ClauseHeads = ["cond", "case", "condp", "match", "->", "->>", "doto", "try", "catch"];

    // Words that mark a part of a form rather than naming anything.
    private static readonly HashSet<string> ClauseWords = ["catch", "finally", "else", "this", "base"];

    private HashSet<string>? _globalNames;

    private HashSet<string> GlobalNames => _globalNames ??= [.. Evaluator.GlobalNames()];

    private JsonArray Diagnose(string uri, string text)
    {
        var result = Diagnostics.Of(text);
        if (result.Count > 0 || _workspace.Find(uri) is not { } file || SymbolResolver.TryCreate(text) is not { } resolver)
            return result;

        var index = new TextIndex(text);
        var syntax = Syntax.Of(text);
        var uses = resolver.Uses.ToList();
        var byStart = uses.GroupBy(u => u.Range.Start).ToDictionary(g => g.Key, g => g.First());
        var opaque = new List<TextRange>();
        FindOpaque(file, text, syntax.Top, opaque);

        void Add(TextRange range, string message, int severity, string code, bool unnecessary = false)
        {
            var diagnostic = new JsonObject
            {
                ["range"] = index.Range(range.Start, range.End),
                ["severity"] = severity,
                ["source"] = "lispish",
                ["code"] = code,
                ["message"] = message
            };
            if (unnecessary) diagnostic["tags"] = new JsonArray(Unnecessary);
            result.Add(diagnostic);
        }

        UndefinedNames(file, text, uses, opaque, Add);
        WrongArity(file, text, syntax, byStart, resolver, opaque, Add);
        foreach (var (range, name) in resolver.UnusedLocals().Where(u => !u.Name.StartsWith('_')))
            Add(range, $"'{name}' is never used", Hint, "unused", unnecessary: true);
        UnusedDefinitions(file, resolver, Add);
        return result;
    }

    private delegate void Report(TextRange range, string message, int severity, string code, bool unnecessary = false);

    private void FindOpaque(FileInfo file, string text, List<Node> nodes, List<TextRange> found)
    {
        foreach (var node in nodes.Where(n => n.Kind == NodeKind.List))
        {
            if (node.Children is [{ Kind: NodeKind.Atom } head, ..] && IsOpaque(file, text[head.Start..head.End]))
                found.Add(new TextRange(node.Start, node.End));
            else
                FindOpaque(file, text, node.Children, found);
        }
    }

    private bool IsOpaque(FileInfo file, string name)
    {
        if (OpaqueHeads.Contains(name)) return true;
        if (file.Definitions.Any(d => d.Name == name && d.Form == "defmacro")) return true;
        if (_crossFile.OriginOf(file, name) is { } origin && origin.File.Definitions.Any(d => d.Name == origin.Name && d.Form == "defmacro"))
            return true;
        return Evaluator.Describe(name) is ("macro", _) && !UnderstoodMacros.Contains(name);
    }

    private void UndefinedNames(FileInfo file, string text, List<SymbolResolver.Use> uses, List<TextRange> opaque, Report add)
    {
        var known = new HashSet<string>(file.Definitions.Select(d => d.Name));
        known.UnionWith(uses.Where(u => !u.IsLocal && u.IsDeclaration).Select(u => u.Name));
        var typeNames = file.Definitions.Where(d => d.SymbolKind is 5 or 11 or 23).Select(d => d.Name).ToList();

        foreach (var require in file.Requires)
        {
            known.UnionWith(require.Refer.Select(r => r.Local));
            // Without a file to read, what the require brings in is not known.
            if (_workspace.Resolve(file, require) is not { } module) return;
            if (require.Alias is null && require.Refer.Count == 0) known.UnionWith(module.Exports);
        }

        // Importing makes type names short, and loading brings in any definitions: neither can be followed.
        if (text.Contains("(import") || text.Contains("(load")) return;

        foreach (var use in uses.Where(u => !u.IsLocal && !u.IsDeclaration))
        {
            var name = use.Name;
            if (known.Contains(name) || ClauseWords.Contains(name) || GlobalNames.Contains(name) || IsNotPlain(name) || typeNames.Any(name.Contains)) continue;
            if (opaque.Any(o => o.Start <= use.Range.Start && use.Range.End <= o.End)) continue;
            add(use.Range, $"'{name}' is not defined", Warning, "undefined-symbol");
        }
    }

    // Names that mean something other than a binding: .NET types and members, module paths, and punctuation.
    private static bool IsNotPlain(string name) =>
        name.Length == 0 || char.IsUpper(name[0]) || !(char.IsLetter(name[0]) || name[0] is '_' or '*' or '<' or '>' or '=' or '+' or '-' or '!' or '?' or '$' or '%')
        || name.IndexOfAny(['.', '/', ':', '@', '#', '[', ']']) >= 0 || name.StartsWith("->", StringComparison.Ordinal) && name.Length > 2;

    private void WrongArity(FileInfo file, string text, Syntax syntax, Dictionary<int, SymbolResolver.Use> byStart,
        SymbolResolver resolver, List<TextRange> opaque, Report add)
    {
        var syntaxOf = new Dictionary<string, Syntax> { [file.Uri] = syntax };

        void Visit(List<Node> nodes, string? parentHead)
        {
            foreach (var node in nodes.Where(n => n.Kind == NodeKind.List))
            {
                var head = node.Children is [{ Kind: NodeKind.Atom } h, ..] ? h : null;
                var headText = head is null ? null : text[head.Start..head.End];
                if (opaque.Any(o => o.Start == node.Start)) continue;
                if (head is not null && (parentHead is null || !ClauseHeads.Contains(parentHead))
                    && byStart.TryGetValue(head.Start, out var use) && !use.IsDeclaration && Expected(file, text, use, resolver, syntaxOf) is { } expected
                    && !HasSplice(text, node))
                {
                    var given = node.Children.Count - 1;
                    var (min, max) = expected;
                    if (given < min || given > max)
                    {
                        var wanted = max == int.MaxValue ? $"at least {min}" : min == max ? $"{min}" : $"{min} to {max}";
                        add(new TextRange(node.Start, node.End),
                            $"'{use.Name}' takes {wanted} argument{(wanted == "1" ? "" : "s")} but is given {given}", Warning, "wrong-arity");
                    }
                }

                Visit(node.Children, headText);
            }
        }

        Visit(syntax.Top, null);
    }

    private static bool HasSplice(string text, Node call) =>
        call.Children.Skip(1).Any(c => c.Start >= 2 && text[c.Start - 1] == '@' && text[c.Start - 2] == ',' || c.Kind == NodeKind.Atom && text[c.Start] == '@');

    // How many arguments a call to a name takes, if the name is one function that is known and written out with its parameters.
    private (int Min, int Max)? Expected(FileInfo file, string text, SymbolResolver.Use use, SymbolResolver resolver,
        Dictionary<string, Syntax> syntaxOf)
    {
        List<string>? parameters = null;
        if (use.IsLocal)
        {
            if (resolver.Resolve(use.Range.Start)?.Declaration is not { } declaration) return null;
            var inner = syntaxOf[file.Uri].ListAround(declaration.Range.Start + 1);
            var form = inner?.Children.FirstOrDefault()?.Start == declaration.Range.Start ? inner.Parent : inner;
            if (form is null || form.Children.Count < 2 || text[form.Children[0].Start..form.Children[0].End] != "define"
                || form.Children[1].Start != (inner == form ? declaration.Range.Start : inner!.Start))
                return null;
            parameters = ParametersOfForm(text, form, use.Name)?.Parameters;
        }
        else if (_crossFile.OriginOf(file, use.Name) is { } origin)
        {
            var named = origin.File.Definitions.Where(d => d.Name == origin.Name).ToList();
            if (named is not [{ SymbolKind: 12, Form: "define" } definition]) return null;
            if (!syntaxOf.TryGetValue(origin.File.Uri, out var other)) syntaxOf[origin.File.Uri] = other = Syntax.Of(origin.File.Text);
            var form = other.Top.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start == definition.Start);
            parameters = form is null ? null : ParametersOfForm(origin.File.Text, form, definition.Name)?.Parameters;
        }

        if (parameters is null) return null;
        var fixedCount = parameters.Count(p => !p.StartsWith('&'));
        return (fixedCount, parameters.Any(p => p.StartsWith('&')) ? int.MaxValue : fixedCount);
    }

    private static void UnusedDefinitions(FileInfo file, SymbolResolver resolver, Report add)
    {
        // Without an export list a file's definitions are all public.
        if (file.ModuleName is null || file.ExportList.Count == 0) return;
        foreach (var definition in file.Definitions.Where(d => d.SymbolKind != 6 && !d.Name.StartsWith('_') && !file.ExportList.Contains(d.Name)))
            if (file.Definitions.Count(d => d.Name == definition.Name) == 1
                && !resolver.Globals(definition.Name).Any(o => !o.IsDeclaration))
                add(new TextRange(definition.NameStart, definition.NameEnd), $"'{definition.Name}' is defined but never used",
                    Hint, "unused", unnecessary: true);
    }
}
