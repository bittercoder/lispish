using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>
/// Diagnostics beyond parse errors: undefined names, calls with the wrong number of arguments, and unused definitions.
/// Each check is conservative: where the meaning of a name or call depends on something not understood (a macro that
/// binds names, a class body, a file that cannot be found) it says nothing.
/// </summary>
internal sealed partial class Server
{
    private const int Warning = 2, Hint = 4;

    // Forms whose insides are not ordinary code: their names are members, fields, clauses or data.
    private static readonly HashSet<string> OpaqueHeads =
    [
        "$", "fstr", "import", "load", "reflect", "require", "module", "needs"
    ];

    // Macros that the resolver understands, so what is inside them is ordinary code.
    // A macro with a body belongs here, or nothing wrong in the body is reported. SymbolResolver says what it binds.
    private static readonly HashSet<string> UnderstoodMacros =
    [
        "when", "unless", "case", "->", "->>", "=>", "doto", "dotimes", "define-async", "if-let", "when-let", "doseq",
        "while", "go", "<!", ">!", "delay-async", "doseq-chan", "select", "receive", "defserver", "match", "defpattern",
        "check-arg", "flow", "pipeline", "defstage",
        // The web host's, which are described as macros once it has been used.
        "defendpoints", "service"
    ];

    // Forms whose list arguments are clauses or steps, not calls as written.
    private static readonly HashSet<string> ClauseHeads =
    [
        "cond", "condp", "extend", "->", "->>", "doto", "try", "catch", "defendpoints", "defserver", "select", "flow",
        "pipeline"
    ];

    // Words that mark a part of a form rather than naming anything.
    private static readonly HashSet<string> ClauseWords = ["catch", "finally", "else", "this", "base"];

    private HashSet<string>? _globalNames;

    private HashSet<string> GlobalNames => _globalNames ??= [.. Evaluator.GlobalNames()];

    // What was last found in each document, with the text it was found in, for the quick fixes to be offered from.
    private readonly Dictionary<string, (string Text, List<Finding> Findings)> _findings = [];

    private JsonArray Diagnose(string uri, string text)
    {
        var findings = Examine(uri, text);
        _findings[uri] = (text, findings);
        var index = new TextIndex(text);
        return new JsonArray([.. findings.Select(f => f.ToJson(uri, index))]);
    }

    private IReadOnlyList<Finding> FindingsOf(string uri, string text) =>
        _findings.TryGetValue(uri, out var last) && last.Text == text ? last.Findings : Examine(uri, text);

    private List<Finding> Examine(string uri, string text)
    {
        // Nothing in a package is the user's to put right.
        if (_workspace.Find(uri) is { IsPackaged: true }) return [];
        var result = Diagnostics.Of(text);
        if (result.Count > 0) return result;
        // A project file is data, which check reads and does not look through for names.
        if (uri.EndsWith("/" + Project.FileName, StringComparison.OrdinalIgnoreCase)) return result;
        AddFlowProblems(result, text);
        if (_workspace.Find(uri) is not { } file || ResolverOf(uri, text) is not { } resolver)
            return result;

        var index = new TextIndex(text);
        var syntax = Syntax.Of(text);
        var uses = resolver.Uses.ToList();
        var byStart = uses.Where(u => u.Kind == UseKind.Code).GroupBy(u => u.Range.Start).ToDictionary(g => g.Key, g => g.First());
        var opaque = new List<TextRange>();
        FindOpaque(file, text, syntax.Top, opaque);

        var seen = new HashSet<(TextRange, string, string)>();
        void Add(TextRange range, string message, int severity, string code, bool unnecessary = false,
            Advice? advice = null, Diagnostic? whole = null)
        {
            if (!seen.Add((range, message, code)) || SeverityOf(code, severity) is not (> 0 and var shown)) return;
            var related = whole?.Secondary.Where(l => l.At.IsKnown && l.Text is not null).Select(l =>
            {
                var start = index.Offset(l.At);
                return (new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1), l.Text!);
            });
            result.Add(new Finding(range, shown, code, message)
            {
                Whole = whole, Related = [.. related ?? []], Hint = advice?.Hint, Fixes = advice is null ? [] : [.. advice.Fixes(text, range)]
            });
        }

        var expansion = ExpandMacros(file, text, syntax, resolver);
        var names = NamesOf(file, text, syntax, uses, expansion);
        BadForms(file, text, resolver, names, opaque, result, Add);
        ShadowedForms(text, resolver, result, Add);
        UndefinedNames(file, text, syntax, resolver, uses, opaque, Add, names);
        DotNetNames(file, uses, resolver, opaque, Add);
        DeprecatedNames(file, text, uses, opaque, Add);
        WrongArity(file, text, syntax, byStart, resolver, opaque, Add);
        foreach (var (range, name) in resolver.UnusedLocals().Where(u => !u.Name.StartsWith('_')))
            Add(range, $"'{name}' is never used", Hint, "unused", unnecessary: true);
        UnusedDefinitions(file, resolver, Add);
        UnawaitedTasks(text, syntax, opaque, Add);
        if (expansion is not null) AnalyseExpansion(expansion, Add);
        return result;
    }

    // A definition that takes a built-in form's name, which is allowed, but changes what the name means where the
    // definition is seen. A local says nothing unless it is called, as a parameter is often named new or types. A
    // reserved name cannot be taken at all.
    private void ShadowedForms(string text, SymbolResolver resolver, List<Finding> findings, Report add)
    {
        var called = resolver.LocalsUsed(range => IsHead(text, range.Start));
        foreach (var use in resolver.Uses.Where(u => u.IsDeclaration && u.Kind == UseKind.Code))
        {
            var name = use.Name;
            if (Evaluator.IsReserved(name))
            {
                // The form's own check may have said so already.
                if (!findings.Any(f => f.Code == "bad-form" && f.Range.Start <= use.Range.End && use.Range.Start <= f.Range.End))
                    add(use.Range, Evaluator.ReservedMessage(name), Warning, "bad-form");
            }
            else if (Evaluator.CoreForms.Find(name) is not null && (!use.IsLocal || called.Contains(use.Range)))
            {
                add(use.Range, $"'{name}' hides the built-in form '{name}' here; lisp/{name} is still the built-in one",
                    Warning, "shadowed-form");
            }
        }
    }

    // The checks again on the document with its macros expanded, reporting only what lies inside an argument as written.
    private void AnalyseExpansion(Expansion expansion, Report add)
    {
        if (SymbolResolver.TryCreate(expansion.Text, FormsFor(expansion.File)) is not { } resolver) return;
        var file = expansion.File;
        var syntax = Syntax.Of(expansion.Text);
        var uses = resolver.Uses.ToList();
        var byStart = uses.Where(u => u.Kind == UseKind.Code).GroupBy(u => u.Range.Start).ToDictionary(g => g.Key, g => g.First());
        var opaque = new List<TextRange>();
        FindOpaque(file, expansion.Text, syntax.Top, opaque);

        void Mapped(TextRange range, string message, int severity, string code, bool unnecessary = false,
            Advice? advice = null, Diagnostic? whole = null)
        {
            if (unnecessary || range.End <= range.Start || range.End > expansion.Map.Length) return;
            var start = expansion.Map[range.Start];
            if (start < 0) return;
            for (var i = range.Start; i < range.End; i++)
                if (expansion.Map[i] != start + i - range.Start) return;
            add(new TextRange(start, start + range.End - range.Start), message, severity, code, advice: advice);
        }

        UndefinedNames(file, expansion.Text, syntax, resolver, uses, opaque, Mapped,
            NamesOf(file, expansion.Text, syntax, uses, expansion));
        DotNetNames(file, uses, resolver, opaque, Mapped);
        WrongArity(file, expansion.Text, syntax, byStart, resolver, opaque, Mapped);
    }

    // A use of a name that is marked with deprecate, in the file that defines it or in the language's library. Its own
    // definition may use it, and so may the deprecate form.
    private void DeprecatedNames(FileInfo file, string text, List<SymbolResolver.Use> uses, List<TextRange> opaque, Report add)
    {
        // Most often nothing that can be seen from here is deprecated, and then no use need be looked into.
        if (!Deprecation.AnyOfCore && file.Deprecations.Count == 0 && _workspace.Files.All(f => f.Deprecations.Count == 0)
            && file.Requires.All(r => _workspace.Resolve(file, r) is not { Deprecations.Count: > 0 }))
            return;

        // What is inside a form that is not looked into may mean anything, but the head of a form names what is called.
        bool Hidden(TextRange use) => opaque.Any(o => o.Start <= use.Start && use.End <= o.End
            && !text.AsSpan(o.Start + 1, use.Start - o.Start - 1).IsWhiteSpace());

        var looked = new Dictionary<string, (Deprecation? Deprecation, FileInfo? From)>(StringComparer.Ordinal);
        (Deprecation?, FileInfo? From) LookUp(string written)
        {
            if (looked.TryGetValue(written, out var found)) return found;
            found = _crossFile.OriginOf(file, written) is { } origin
                ? (origin.File.Deprecations.GetValueOrDefault(origin.Name), origin.File)
                : (file.Deprecations.GetValueOrDefault(written)
                   ?? (file.Definitions.Any(d => d.Name == written) ? null : Deprecation.OfCore(written)), null);
            return looked[written] = found;
        }

        foreach (var use in uses.Where(u => !u.IsLocal && !u.IsDeclaration && u.Kind == UseKind.Code))
        {
            var (deprecation, from) = LookUp(use.Name);
            var here = from is null || from.Uri == file.Uri;
            if (deprecation is null || Hidden(use.Range)) continue;
            if (here && file.Definitions.Any(d =>
                    d.Name == deprecation.Name && d.Start <= use.Range.Start && use.Range.End <= d.End))
                continue;

            var replacement = deprecation.Replacement is { } name ? Writable(file, here ? null : from, use.Name, name) : null;
            var said = deprecation with { Use = replacement is null ? deprecation.Use : new Symbol(replacement) };
            add(use.Range, said.Message(use.Name), Warning, "deprecated",
                advice: replacement is null ? null : new Advice(null, Advice.Renames(use.Name, [replacement])));
        }
    }

    // How the replacement can be written where the old name is, so that it means what was meant; null if it cannot be.
    // From is the file that the old name came from, or null if it is this one or the language's.
    private string? Writable(FileInfo file, FileInfo? from, string used, string replacement)
    {
        bool Global() => GlobalNames.Contains(replacement) && file.Definitions.All(d => d.Name != replacement);
        bool Defines(FileInfo other) => other.Definitions.Any(d => d.Name == replacement);

        // One written with an alias means something only in the file that gave the alias.
        if (replacement.IndexOf('/') > 0)
            return from is null && _crossFile.OriginOf(file, replacement) is not null ? replacement : null;
        var slash = used.IndexOf('/');
        if (from is not null && slash > 0 && used.Length > 1)
            return from.Exports.Contains(replacement) ? used[..(slash + 1)] + replacement
                : !Defines(from) && Global() ? replacement : null;
        if (from is null)
            return Defines(file) || _crossFile.OriginOf(file, replacement) is not null || Global() ? replacement : null;
        if (!Defines(from)) return Global() ? replacement : null;
        return _crossFile.OriginOf(file, replacement)?.File.Uri == from.Uri ? replacement : null;
    }

    // A statement of an async body that calls a function defined here with define-async gives a task. As the last it is
    // what the body returns, and as any other it is dropped; either way nothing waits for it, which is seldom meant.
    // Only calls of what the file defines are known, and only the statements themselves are looked at.
    private static void UnawaitedTasks(string text, Syntax syntax, List<TextRange> opaque, Report add)
    {
        var asyncNames = new HashSet<string>();
        void Collect(List<Node> nodes)
        {
            foreach (var node in nodes.Where(n => n.Kind == NodeKind.List))
            {
                if (node.Children is [{ Kind: NodeKind.Atom } head, { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } name, ..] }, ..]
                    && text[head.Start..head.End] == "define-async")
                    asyncNames.Add(text[name.Start..name.End]);
                Collect(node.Children);
            }
        }

        void Check(List<Node> nodes)
        {
            foreach (var node in nodes.Where(n => n.Kind == NodeKind.List))
            {
                if (opaque.Any(o => o.Start == node.Start)) continue;
                if (node.Children is [{ Kind: NodeKind.Atom } head, var parameters, .. var body]
                    && text[head.Start..head.End] is var kind && (kind == "async-lambda" || kind == "define-async")
                    && parameters.Kind == NodeKind.List)
                {
                    // A define-async names the function first, so its own name is not a parameter.
                    var names = parameters.Children.Skip(kind == "define-async" ? 1 : 0).Select(c => text[c.Start..c.End]).ToHashSet();
                    foreach (var statement in body)
                    {
                        if (statement is { Kind: NodeKind.List, Children: [{ Kind: NodeKind.Atom } callee, ..] }
                            && text[callee.Start..callee.End] is var called && asyncNames.Contains(called) && !names.Contains(called))
                            add(new TextRange(statement.Start, statement.End),
                                $"'{called}' gives a task that is not awaited: use await, or keep the task", Warning, "unawaited-task");
                    }
                }

                Check(node.Children);
            }
        }

        Collect(syntax.Top);
        if (asyncNames.Count > 0) Check(syntax.Top);
    }

    // Whole is all there is to say, where a terminal can show more than the message.
    private delegate void Report(TextRange range, string message, int severity, string code, bool unnecessary = false,
        Advice? advice = null, Diagnostic? whole = null);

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

    private bool IsUserMacro(FileInfo file, string name) =>
        _crossFile.OriginOf(file, name) is { File.IsBuiltIn: false } origin
        && origin.File.Definitions.Where(d => d.Name == origin.Name && d.SymbolKind != 6).ToList() is { Count: > 0 } defined
        && defined.All(d => d.Form == "defmacro");

    // A macro that says how it is written, and that cannot be seen through by expanding it, is read by what it says.
    private bool IsReadByShape(FileInfo file, string name) =>
        _crossFile.OriginOf(file, name) is { File.IsBuiltIn: false } origin
        && MacroShapes.In(origin.File.Text).GetValueOrDefault(origin.Name) is not null
        && FindTemplate(file, name, []) is null;

    private bool IsOpaque(FileInfo file, string name)
    {
        if (OpaqueHeads.Contains(name)) return true;
        if (IsReadByShape(file, name)) return false;
        if (file.Definitions.Any(d => d.Name == name && d.Form == "defmacro")) return true;
        // What is written in a built-in macro, such as an expression of f/where, is checked as any code is.
        if (_crossFile.OriginOf(file, name) is { File.IsBuiltIn: false } origin && origin.File.Definitions.Any(d => d.Name == origin.Name && d.Form == "defmacro"))
            return true;
        return Evaluator.Describe(name) is ("macro", _) && !UnderstoodMacros.Contains(name);
    }

    // The names that the program has at its top level, and whether that is all of them: a file that cannot be read, or
    // a macro that cannot be followed, may give it any other.
    /// <param name="Unread">Names that may be macros or forms, but cannot be read to tell.</param>
    private sealed record ProgramNames(HashSet<string> Known, bool Complete, HashSet<string> Unread);

    private ProgramNames NamesOf(FileInfo file, string text, Syntax syntax, List<SymbolResolver.Use> uses, Expansion? expansion)
    {
        // Nor can what an extension adds be known, where its code has not been run and it does not say.
        var libraries = _workspace.LibrariesOf(file.Uri);
        // A macro call that cannot be followed may have defined any name.
        var complete = expansion is not { Unanalysable: true } && libraries is not { HasUnknownNames: true };
        var known = new HashSet<string>(file.Definitions.Select(d => d.Name));
        if (expansion is not null) known.UnionWith(expansion.Known);
        known.UnionWith(libraries?.ListedNames ?? []);
        known.UnionWith(uses.Where(u => !u.IsLocal && u.IsDeclaration).Select(u => u.Name));
        // What an extension lists may be a form or a macro, whose arguments are not code.
        var unread = new HashSet<string>(libraries?.ListedNames ?? []);

        foreach (var require in file.Requires)
        {
            known.UnionWith(require.Refer.Select(r => r.Local));
            var plain = require.Alias is null && require.Refer.Count == 0 && !require.IsLoad;
            // Without a file to read, a require that names what it brings in is still understood; a plain one is not.
            if (_workspace.Resolve(file, require) is not { } module)
            {
                if (plain) complete = false;
                unread.UnionWith(require.Refer.Select(r => r.Local));
                continue;
            }

            if (plain) known.UnionWith(module.Exports);
        }

        // What loaded files define is known if every load can be followed; any other load brings in definitions that cannot be.
        if (_crossFile.LoadedNames(file) is { } loaded) known.UnionWith(loaded);
        else complete = false;

        known.UnionWith(ImportedNames(text, syntax.Top));
        known.UnionWith(ProtocolFunctions(text, syntax.Top).Keys);
        // The words that the expressions of a data frame's verbs are written with.
        if (file.Requires.Any(r => r.ByName && r.Target == "lispish/frames.lsp")) known.UnionWith(["col", "desc", "lit", "sum", "mean", "median", "n-distinct"]);
        return new ProgramNames(known, complete, unread);
    }

    private void UndefinedNames(FileInfo file, string text, Syntax syntax, SymbolResolver resolver, List<SymbolResolver.Use> uses, List<TextRange> opaque, Report add, ProgramNames names)
    {
        // A name that cannot be told apart from one that a file or a macro gives is not judged.
        if (!names.Complete) return;
        var known = names.Known;
        var typeNames = file.Definitions.Where(d => d.SymbolKind is 5 or 11 or 23 && d.Aliased is null).Select(d => d.Name).ToList();

        // A web.lsp require or a defendpoints makes the workspace a web program's. Another call of the host's, such as
        // (serve), is easily a name of a program's own, so it speaks only for the file it is in.
        var defined = Workspace.Defined(_workspace.Files.Concat(
            file.Requires.Select(r => _workspace.Resolve(file, r)).OfType<FileInfo>()));
        var usesWebHost = file.UsesWebHost(defined) || _workspace.Files.Any(f => f.DeclaresWebHost);
        foreach (var use in uses.Where(u => !u.IsLocal && !u.IsDeclaration && u.Kind == UseKind.Code))
        {
            var name = use.Name;
            if (known.Contains(name) || ClauseWords.Contains(name) || GlobalNames.Contains(Evaluator.Unprefixed(name))
                || usesWebHost && WebHost.Names.Contains(name) || IsNotPlain(name) || typeNames.Any(name.Contains)) continue;
            if (opaque.Any(o => o.Start <= use.Range.Start && use.Range.End <= o.End)) continue;
            // A pattern may be named by a type, or by a defpattern of any file, so what starts one is not judged.
            if (resolver.IsPatternHead(use.Range.Start)) continue;
            add(use.Range, $"'{name}' is not defined", Warning, "undefined-symbol",
                advice: AdviseName(name, use.Range, syntax, resolver, known));
        }
    }

    // The functions that (defprotocol name (function (parameter...))...) defines, with the names of their parameters.
    private static Dictionary<string, List<string>> ProtocolFunctions(string text, List<Node> nodes)
    {
        var found = new Dictionary<string, List<string>>();
        void Visit(List<Node> level)
        {
            foreach (var node in level.Where(n => n.Kind == NodeKind.List))
            {
                if (node.Children is [{ Kind: NodeKind.Atom } head, _, ..] && Word(text, head) == "defprotocol")
                    foreach (var signature in node.Children.Skip(2))
                        if (signature.Children is [{ Kind: NodeKind.Atom } name, { Kind: NodeKind.List } parameters] && signature.Kind == NodeKind.List)
                            found[Word(text, name)] = ParameterNames(text, parameters, 0);
                Visit(node.Children);
            }
        }

        Visit(nodes);
        return found;
    }

    // The names that (import Type :as name) and (import (Namespace Type...)) give to types, wherever they are written.
    // (import Namespace) brings in no name, only extension methods.
    private static IEnumerable<string> ImportedNames(string text, List<Node> nodes)
    {
        foreach (var node in nodes.Where(n => n.Kind == NodeKind.List))
        {
            if (node.Children is [{ Kind: NodeKind.Atom } head, ..] && Evaluator.Unprefixed(Word(text, head)) == "import")
            {
                if (node.Children is [_, _, { Kind: NodeKind.Atom } key, { Kind: NodeKind.Atom } alias] && Word(text, key) == ":as")
                    yield return Word(text, alias);
                else if (node.Children is [_, { Kind: NodeKind.List } group])
                    foreach (var type in group.Children.Skip(1).Where(c => c.Kind == NodeKind.Atom)) yield return Word(text, type);
            }

            foreach (var name in ImportedNames(text, node.Children)) yield return name;
        }
    }

    // Names that mean something other than a binding: .NET types and members, module paths, and punctuation.
    private static bool IsNotPlain(string name) =>
        name.Length == 0 || char.IsUpper(name[0]) || !(char.IsLetter(name[0]) || name[0] is '_' or '*' or '<' or '>' or '=' or '+' or '-' or '!' or '?' or '$' or '%')
        || name.IndexOfAny(['.', '/', ':', '@', '#', '[', ']']) >= 0 || name.StartsWith("->", StringComparison.Ordinal) && name.Length > 2;

    // Every call to a name that is written as one, leaving out lists that are clauses, and what is in opaque forms.
    // A call of a macro that the file defines or imports is yielded too, though what is inside it is not.
    private IEnumerable<(Node Call, SymbolResolver.Use Use)> CallSites(FileInfo file, string text, Syntax syntax,
        Dictionary<int, SymbolResolver.Use> byStart, SymbolResolver resolver, List<TextRange> opaque)
    {
        IEnumerable<(Node, SymbolResolver.Use)> Visit(List<Node> nodes, string? parentHead)
        {
            foreach (var node in nodes.Where(n => n.Kind == NodeKind.List))
            {
                var head = node.Children is [{ Kind: NodeKind.Atom } h, ..] ? h : null;
                if (opaque.Any(o => o.Start == node.Start))
                {
                    if (head is not null && (parentHead is null || !ClauseHeads.Contains(parentHead))
                        && byStart.TryGetValue(head.Start, out var macro) && !macro.IsLocal && !macro.IsDeclaration
                        && IsUserMacro(file, macro.Name) && !HasSplice(text, node))
                        yield return (node, macro);
                    continue;
                }


                if (head is not null && (parentHead is null || !ClauseHeads.Contains(parentHead))
                    && byStart.TryGetValue(head.Start, out var use) && !use.IsDeclaration && !HasSplice(text, node)
                    && !resolver.IsNotACall(node.Start))
                    yield return (node, use);
                foreach (var inner in Visit(node.Children, head is null ? null : text[head.Start..head.End])) yield return inner;
            }
        }

        return Visit(syntax.Top, null);
    }

    private void WrongArity(FileInfo file, string text, Syntax syntax, Dictionary<int, SymbolResolver.Use> byStart,
        SymbolResolver resolver, List<TextRange> opaque, Report add)
    {
        var syntaxOf = new Dictionary<string, Syntax> { [file.Uri] = syntax };
        IReadOnlyList<SExprBase>? parsed = null; // for what running would say, made where a count is first wrong
        List? ListAt(int offset)
        {
            var at = new TextIndex(text);
            var pending = new Stack<SExprBase>(parsed ??= SourceStore.Parse(text));
            while (pending.TryPop(out var code))
                if (code is List { IsEmpty: false } list)
                {
                    if (list.Position.IsKnown && at.Offset(list.Position) == offset) return list;
                    foreach (var item in list) pending.Push(item);
                }

            return null;
        }

        foreach (var (call, use) in CallSites(file, text, syntax, byStart, resolver, opaque))
        {
            if (SignaturesOfCallee(file, text, use, resolver, syntaxOf, builtIns: false) is not { } signatures) continue;
            var given = call.Children.Count - 1;
            if (signatures.Any(s => Accepts(s, given))) continue;
            // Read, as a set or a vector is more than one node of the syntax tree.
            if (ArgumentsOf(text[call.Start..call.End]) is not { } read || signatures.Any(s => Accepts(s, read))) continue;
            given = read;
            // A name defined more than once may have been given any of its definitions by the time a call runs.
            var wanted = signatures.Select(Wanted).Distinct().ToList();
            var all = wanted.Count == 1 ? wanted[0] : string.Join(", ", wanted[..^1]) + " or " + wanted[^1];

            // What running says can be told where this file holds the one definition there is.
            Diagnostic? whole = null;
            if (!use.IsLocal && (_crossFile.OriginOf(file, use.Name) is not { } origin || origin.File.Uri == file.Uri)
                && file.Definitions.Where(d => d.Name == use.Name).ToList() is [var definition]
                && ListAt(call.Start) is { } called && ListAt(definition.Start) is { } defining)
                whole = Evaluator.ArityDiagnostic(called, defining);
            add(new TextRange(call.Start, call.End),
                $"'{use.Name}' takes {all} argument{Plural(all)} but is given {given}", Warning, "wrong-arity",
                whole: whole);
        }

        // The functions of the core library.
        var skipped = opaque.Concat(Forms(text, syntax.Top, NotCalls.Contains))
            .Concat(FrameVerbs(file, text, syntax.Top)).ToList();
        foreach (var (call, use) in CallSites(file, text, syntax, byStart, resolver, skipped))
        {
            if (use.IsLocal || skipped.Any(o => o.Start <= call.Start && call.End <= o.End)
                || file.Definitions.Any(d => d.Name == use.Name) || _crossFile.OriginOf(file, use.Name) is not null
                || Evaluator.CoreArity(use.Name) is not var (required, most))
                continue;
            // Read, as a set or a vector is more than one node of the syntax tree.
            if (ArgumentsOf(text[call.Start..call.End]) is not { } given || given >= required && given <= most) continue;
            var all = most == int.MaxValue ? $"at least {required}" : required == most ? $"{required}" : $"{required} to {most}";
            add(new TextRange(call.Start, call.End),
                $"'{use.Name}' takes {all} argument{Plural(all)} but is given {given}", Warning, "wrong-arity",
                whole: ListAt(call.Start) is { } called ? Evaluator.CoreArityDiagnostic(called, use.Name) : null);
        }

        foreach (var member in MemberCalls(file, text, syntax, opaque, syntaxOf))
        {
            var given = member.Arguments.Count;
            if (member.Signatures.Any(s => Accepts(s, given))) continue;
            var wanted = member.Signatures.Select(Wanted).Distinct().ToList();
            var all = wanted.Count == 1 ? wanted[0] : string.Join(", ", wanted[..^1]) + " or " + wanted[^1];
            add(new TextRange(member.Call.Start, member.Call.End),
                $"'{member.Name}' takes {all} argument{Plural(all)} but is given {given}", Warning, "wrong-arity");
        }
    }

    // The calls of the verbs of data frames, in whose expressions words such as count are the verbs' own.
    private static IEnumerable<TextRange> FrameVerbs(FileInfo file, string text, List<Node> nodes)
    {
        var required = file.Requires.Where(r => r.ByName && r.Target == "lispish/frames.lsp").ToList();
        if (required.Count == 0) return [];
        var referred = required.SelectMany(r => r.Refer.Select(x => x.Local)).ToHashSet();
        return Forms(text, nodes, word => referred.Contains(word)
            || required.Any(r => r.Alias is { } alias && word.StartsWith(alias + "/", StringComparison.Ordinal)));
    }

    // "1 argument" and "at least 1 argument", but "0 arguments" and "1 to 2 arguments".
    private static string Plural(string count) => count is "1" or "at least 1" ? "" : "s";

    private static int? ArgumentsOf(string call)
    {
        try
        {
            return Parser.ParseAll(call) is [List list] ? list.Count - 1 : null;
        }
        catch (ParseException)
        {
            return null;
        }
    }

    // How few and how many arguments a list of parameters takes: what follows &optional may be left out, and after
    // &key or a rest marker there is no most.
    private static (int Required, int Most) Taken(List<string> parameters)
    {
        int required = 0, optional = 0;
        var mayBeLeftOut = false;
        foreach (var parameter in parameters)
        {
            if (parameter == "&optional") mayBeLeftOut = true;
            else if (parameter.StartsWith('&')) return (required, int.MaxValue);
            else if (mayBeLeftOut) optional++;
            else required++;
        }

        return (required, required + optional);
    }

    private static bool Accepts(List<string> parameters, int given)
    {
        var (required, most) = Taken(parameters);
        return given >= required && given <= most;
    }

    private static string Wanted(List<string> parameters)
    {
        var (required, most) = Taken(parameters);
        return most == int.MaxValue ? $"at least {required}" : required == most ? $"{required}" : $"{required} to {most}";
    }

    // The record that a predicate (name?) or an accessor (name-field) belongs to, in the same file, each taking one argument.
    private static Definition? RecordMember(FileInfo file, string name) =>
        file.Definitions.FirstOrDefault(d => d.Form == "defrecord" && !file.Definitions.Any(o => o.Name == name)
            && (name == d.Name + "?" || name.StartsWith(d.Name + "-", StringComparison.Ordinal)
                && ParametersOfDefinition(file.Text, d) is { } record && record.Parameters.Contains(name[(d.Name.Length + 1)..])));

    private static bool HasSplice(string text, Node call) =>
        call.Children.Skip(1).Any(c => c.Start >= 2 && text[c.Start - 1] == '@' && text[c.Start - 2] == ',' || c.Kind == NodeKind.Atom && text[c.Start] == '@');

    // The parameters of what a name calls: one list for each definition that the name has, if every one is known and
    // written out with its parameters.
    private List<List<string>>? SignaturesOfCallee(FileInfo file, string text, SymbolResolver.Use use, SymbolResolver resolver,
        Dictionary<string, Syntax> syntaxOf, bool builtIns)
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
            return parameters is null ? null : [parameters];
        }
        else if (_crossFile.OriginOf(file, use.Name) is null && RecordMember(file, use.Name) is not null)
            return [["(record)"]];
        else if (_crossFile.OriginOf(file, use.Name) is null && file.Definitions.All(d => d.Name != use.Name)
                 && ProtocolFunctions(text, syntaxOf[file.Uri].Top).TryGetValue(use.Name, out var protocol))
            return [protocol];
        else if (_crossFile.OriginOf(file, use.Name) is { } origin)
        {
            var named = origin.File.Definitions.Where(d => d.Name == origin.Name && d.SymbolKind != 6).ToList();
            if (named.Count == 0 || named.Any(d => d.Form is not ("define" or "define-async" or "defgeneric" or "defrecord" or "defmacro") || d is { Form: "define", SymbolKind: not 12 })) return null;
            if (!syntaxOf.TryGetValue(origin.File.Uri, out var other)) syntaxOf[origin.File.Uri] = other = Syntax.Of(origin.File.Text);
            var found = new List<List<string>>();
            foreach (var definition in named)
            {
                var form = other.Top.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start == definition.Start);
                if (form is null || ParametersOfForm(origin.File.Text, form, definition.Name)?.Parameters is not { } each) return null;
                found.Add(each);
            }

            return found;
        }

        if (parameters is null && builtIns && !use.IsLocal && _crossFile.OriginOf(file, use.Name) is null
            && Evaluator.Describe(use.Name) is (_, { Length: > 2 } signature))
            parameters = Join(signature[1..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1));
        return parameters is null ? null : [parameters];
    }

    // A module exports only the names in its export list, so with none (or an empty one) every definition is private.
    // A file that is not a module has all its definitions global. Only what is called by its name is judged: a class,
    // interface or exception may be reached from .NET code, and a generic function is called through its methods.
    private static void UnusedDefinitions(FileInfo file, SymbolResolver resolver, Report add)
    {
        if (file.ModuleName is null) return;
        bool Used(string name) => resolver.Globals(name).Any(o => !o.IsDeclaration);
        foreach (var definition in file.Definitions.Where(d => d.Form is "define" or "defmacro" or "defrecord"
                     && !d.Name.StartsWith('_') && d.Name != "main" && !file.ExportList.Contains(d.Name)))
        {
            if (file.Definitions.Count(d => d.Name == definition.Name) != 1 || Used(definition.Name)) continue;
            // A record is also used through its predicate and accessors.
            if (definition.Form == "defrecord" && resolver.Uses.Any(u => !u.IsLocal && !u.IsDeclaration
                    && (u.Name == definition.Name + "?" || u.Name.StartsWith(definition.Name + "-", StringComparison.Ordinal))))
                continue;
            add(new TextRange(definition.NameStart, definition.NameEnd), $"'{definition.Name}' is defined but never used",
                Hint, "unused", unnecessary: true);
        }
    }
}

internal sealed partial class Server
{
    private JsonNode? InlayHints(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var uri = UriOf(parameters);
        var result = new JsonArray();
        if (!_inlayHintsEnabled || _workspace.Find(uri) is not { } file || ResolverOf(uri, text) is not { } resolver) return result;
        var index = new TextIndex(text);
        var range = parameters["range"]!;
        var from = index.Offset((int)range["start"]!["line"]!, (int)range["start"]!["character"]!);
        var to = index.Offset((int)range["end"]!["line"]!, (int)range["end"]!["character"]!);
        var syntax = Syntax.Of(text);
        var byStart = resolver.Uses.Where(u => u.Kind == UseKind.Code).GroupBy(u => u.Range.Start).ToDictionary(g => g.Key, g => g.First());
        var opaque = new List<TextRange>();
        FindOpaque(file, text, syntax.Top, opaque);
        var syntaxOf = new Dictionary<string, Syntax> { [file.Uri] = syntax };

        var calls = new List<(List<Node> Arguments, List<List<string>> Signatures)>();
        foreach (var (call, use) in CallSites(file, text, syntax, byStart, resolver, opaque))
            if (SignaturesOfCallee(file, text, use, resolver, syntaxOf, builtIns: true) is { } found)
                calls.Add(([.. call.Children.Skip(1)], found));
        foreach (var member in MemberCalls(file, text, syntax, opaque, syntaxOf)) calls.Add((member.Arguments, member.Signatures));

        foreach (var (arguments, signatures) in calls)
        {
            // With several definitions, the one that takes this many arguments; a single one is hinted however many are given.
            var names = signatures.Count == 1 ? signatures[0] : signatures.FirstOrDefault(s => Accepts(s, arguments.Count));
            if (names is null) continue;
            for (var i = 0; i < arguments.Count && i < names.Count; i++)
            {
                var name = names[i];
                var argument = arguments[i];
                if (name.StartsWith('&') || name.StartsWith('(') || argument.Start < from || argument.Start > to) continue;
                if (argument.Kind == NodeKind.Atom && text[argument.Start..argument.End] == name) continue;
                var (line, character) = index.PositionOf(argument.Start);
                result.Add(new JsonObject
                {
                    ["position"] = Diagnostics.Position(line, character),
                    ["label"] = name + ":",
                    ["kind"] = 2, // parameter
                    ["paddingRight"] = true
                });
            }
        }

        return result;
    }
}
