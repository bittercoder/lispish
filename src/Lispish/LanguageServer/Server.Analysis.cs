using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>
/// Diagnostics beyond parse errors: undefined names, calls with the wrong number of arguments, and unused definitions.
/// Each check is conservative: where the meaning of a name or call depends on something not understood (a macro that
/// binds names, a class body, a file that cannot be found) it says nothing.
/// </summary>
internal sealed partial class Server
{
    private const int Error = 1, Warning = 2, Hint = 4;

    // Forms whose insides are not ordinary code: their names are members, fields, clauses or data.
    private static readonly HashSet<string> OpaqueHeads =
    [
        "$", "fstr", "import", "load", "reflect", "require", "module", "needs"
    ];

    // Macros that the resolver understands, so what is inside them is ordinary code, besides those of the library that
    // declare a shape.
    // A macro with a body belongs here or declares a shape, or nothing wrong in the body is reported.
    private static readonly HashSet<string> UnderstoodMacros =
    [
        "case", "->", "->>", "=>", "doto", "define-async", "defn-async", "go", "<!", ">!", "delay-async", "select",
        "receive", "defserver", "match", "defpattern", "defunion", "defunion-types",
        "check-arg", "flow", "pipeline", "defstage",
        // The web host's, which are described as macros once it has been used.
        "defendpoints", "service"
    ];

    // Forms whose list arguments are clauses or steps, not calls as written.
    private static readonly HashSet<string> ClauseHeads =
    [
        "condp", "extend", "defendpoints", "defserver", "select", "flow", "pipeline"
    ];

    // Whether the list at a place in a form of a head is a clause, or a step of a thread, rather than a call as written.
    // A thread's first argument is a call, unless the thread is itself a step.
    private static bool IsClausePlace(string? parentHead, int place, bool parentIsStep) =>
        parentHead is not null && (ClauseHeads.Contains(parentHead) || IsThread(parentHead) && (parentIsStep || place > 1));

    // Forms whose lists are names, fields, patterns or signatures, not calls.
    private static readonly HashSet<string> NotCalls =
    [
        "defrecord", "defunion", "defclass", "definterface", "defprotocol", "defgeneric", "defmethod", "defexception",
        "extend", "reify", "defserver", "declare-dotnet", "flow", "pipeline", "import", "module", "require", "quote",
        "quasiquote", .. DefinitionHeads.Functions
    ];

    // The ranges of the lists that start with one of some words. A lambda's parameters are not a call, though its body has
    // calls, so only the parameter list is given for it.
    private static IEnumerable<TextRange> Forms(string text, List<Node> nodes, Func<string, bool> wanted)
    {
        foreach (var node in nodes.Where(n => n.IsContainer))
        {
            if (node is { Head: { } head } && Word(text, head) is var word && wanted(word))
            {
                // Only the parameters of a lambda or a method are no call.
                if (DefinitionHeads.IsLambda(word) || word == "defmethod")
                {
                    var at = word == "defmethod" ? 2 : 1;
                    if (node.Children.Count > at) yield return new TextRange(node.Children[at].Start, node.Children[at].End);
                }
                else if (DefinitionHeads.IsDefn(word))
                {
                    // Only the parameters are no call.
                    if (TextDefinition.Of(text, node) is { Parameters: var parameters })
                        yield return new TextRange(parameters.Start, parameters.End);
                }
                // Only the name and what each clause binds are no call.
                else if (word == "defserver")
                {
                    if (node.Children.Count > 1) yield return new TextRange(node.Children[1].Start, node.Children[1].End);
                    foreach (var clause in node.Children.Skip(2).Where(c => c is { Head: not null, Children.Count: > 1 }))
                    {
                        // What a call clause says it replies with is no call either.
                        var bound = Word(text, clause.Head!) == "init" ? 1
                            : clause.Children.Count > 4 && Word(text, clause.Children[3]) == ":returns" ? 4
                            : 2;
                        yield return new TextRange(clause.Children[1].Start,
                            clause.Children[Math.Min(bound, clause.Children.Count - 1)].End);
                    }
                }
                else
                {
                    yield return new TextRange(node.Start, node.End);
                    continue;
                }
            }

            foreach (var found in Forms(text, node.Children, wanted)) yield return found;
        }
    }

    // Words that mark a part of a form rather than naming anything.
    private static readonly HashSet<string> ClauseWords = ["catch", "finally", "else", "this", "base"];

    private HashSet<string>? _globalNames;

    private HashSet<string> GlobalNames => _globalNames ??= [.. Evaluator.GlobalNames()];

    // What was last found in each document, with the text it was found in, for the quick fixes to be offered from.
    private readonly Dictionary<string, (string Text, List<Finding> Findings)> _findings = [];

    // The type worked out for each name that is bound, by where it is declared, in the text it was last found in.
    private readonly Dictionary<string, (string Text, Dictionary<int, TypeExpr> Types)> _worked = [];

    private Dictionary<int, TypeExpr> WorkedOut(string uri, string text)
    {
        if (!_worked.TryGetValue(uri, out var last) || last.Text != text) Examine(uri, text);
        return _worked.TryGetValue(uri, out last) && last.Text == text ? last.Types : [];
    }

    private JsonArray Diagnose(string uri, string text)
    {
        _findings.Remove(uri);
        return Json(uri, text, FindingsOf(uri, text));
    }

    private static JsonArray Json(string uri, string text, IReadOnlyList<Finding> findings)
    {
        var index = new TextIndex(text);
        return new JsonArray([.. findings.Select(f => f.ToJson(uri, index))]);
    }

    private IReadOnlyList<Finding> FindingsOf(string uri, string text)
    {
        if (_findings.TryGetValue(uri, out var last) && last.Text == text) return last.Findings;
        var findings = Examine(uri, text);
        _findings[uri] = (text, findings);
        return findings;
    }

    // The clauses of a project.lsp that say how its files are judged, which nothing else of an editor's would report.
    private void AddProjectLanguageProblems(List<Finding> findings, string text)
    {
        IReadOnlyList<SExprBase> forms;
        try
        {
            forms = new SourceLists(text).Forms;
        }
        catch (ParseException)
        {
            return;
        }

        if (forms is not [List { IsEmpty: false, First: Symbol { Name: "project" } } project, ..]) return;
        foreach (var clause in project.Rest.OfType<List>())
        {
            if (clause is not { IsEmpty: false, First: KeywordValue { Name: "language" or "strict" } word }) continue;
            var error = word.Name == "strict" ? Project.RetiredStrict(clause) : LanguageClause.Wrong(clause, inProject: true);
            if (error is not null && SeverityOf("bad-form", Error) is > 0 and var severity)
                findings.Add(Diagnostics.From(text, error.Diagnostic, error.Position, error.Detail, severity, "bad-form"));
        }
    }

    private List<Finding> Examine(string uri, string text)
    {
        _scopes.Clear();
        // Nothing in a package is the user's to put right.
        if (_workspace.Find(uri) is { IsPackaged: true }) return [];
        var result = Diagnostics.Of(text);
        if (result.Count > 0)
        {
            result.AddRange(FindingsAsFarAsWritten(uri, text));
            return result;
        }

        // A project file is data, which check reads and does not look through for names.
        if (uri.EndsWith("/" + Project.FileName, StringComparison.OrdinalIgnoreCase))
        {
            AddProjectLanguageProblems(result, text);
            return result;
        }
        AddFlowProblems(result, text);
        if (_workspace.Find(uri) is not { } file || ResolverOf(uri, text) is not { } resolver)
            return result;

        var index = new TextIndex(text);
        var syntax = Syntax.Of(text);
        var lists = new SourceLists(text);
        var uses = resolver.Uses.ToList();
        var byStart = uses.Where(u => u.Kind == UseKind.Code).GroupBy(u => u.Range.Start).ToDictionary(g => g.Key, g => g.First());
        var seen = new HashSet<(TextRange, string, string)>();
        void Add(TextRange range, string message, int severity, string code, bool unnecessary = false,
            Advice? advice = null, Func<Diagnostic?>? whole = null)
        {
            if (!seen.Add((range, message, code)) || SeverityOf(code, severity) is not (> 0 and var shown)) return;
            var said = whole?.Invoke();
            result.Add(new Finding(range, shown, code, message)
            {
                Whole = said, Related = said is null ? [] : Diagnostics.Related(index, text, said), Hint = advice?.Hint, Fixes = advice is null ? [] : [.. advice.Fixes(text, range)]
            });
        }

        var expansion = ExpandMacros(file, text, syntax, resolver);
        var names = NamesOf(file, text, syntax, uses, expansion);
        var opaque = Remembered(name => IsOpaque(file, name)); // asked of every list, and reads the definitions
        var unjudged = Unjudged(file, text, syntax, byStart, names, opaque);
        // The arguments of fstr and $ are run as they are written, so a form among them fails as any other does.
        var badlyFormed = Unjudged(file, text, syntax, byStart, names,
            name => !RunsItsArguments(file, name) && opaque(name));
        var oldForms = new Spans();
        BadForms(file, text, lists, resolver, names, badlyFormed, unjudged, result, Add,
            ExpectedToThrow(file, text, syntax), oldForms);
        ShadowedForms(file, text, resolver, result, Add);
        TypeNamings(text, lists, syntax, result, Add);
        UndefinedNames(file, text, syntax, resolver, uses, unjudged, Add, names);
        DotNetNames(file, uses, resolver, unjudged, names, Add);
        DeprecatedNames(file, text, uses, unjudged, Add);
        WrongArity(file, text, lists, syntax, byStart, resolver, unjudged, Add);
        var worked = new Dictionary<int, TypeExpr>();
        WrongTypes(file, text, lists, syntax, byStart, resolver, unjudged, names, result, seen, worked);
        _worked[uri] = (text, worked);
        DishonestShapes(file, text, lists, Add);
        WrongMetadata(file, text, lists, names, result, seen);
        WrongConstraints(uri, text, lists, names, result, seen);
        WrongEffects(file, text, lists, result, seen);
        WrongDeclarations(file, text, lists, resolver, Add);
        foreach (var (range, name) in resolver.UnusedLocals().Where(u => !u.Name.StartsWith('_')))
            Add(range, $"'{name}' is never used", Hint, "unused", unnecessary: true);
        UnusedDefinitions(file, resolver, Add);
        UnawaitedTasks(text, syntax, unjudged, Add);
        // An error at the same call says more than that its task is not awaited.
        var wrongAt = result.Where(f => f.Severity == Error).Select(f => f.Range.Start).ToHashSet();
        result.RemoveAll(f => f.Code == "unawaited-task" && wrongAt.Contains(f.Range.Start));
        if (expansion is not null) AnalyseExpansion(expansion, text, result, Add);
        // An old form is to be written anew first: what strict mode asks of it is asked of what that makes.
        result.RemoveAll(f => f.IsOfStrictMode && f.Severity <= Warning && oldForms.Holds(f.Range));
        return result;
    }

    // A text that stops inside a list, map or set is judged with what it is missing put in. Only errors and warnings
    // are kept, as a name in what is half written has not had the chance to be used.
    private List<Finding> FindingsAsFarAsWritten(string uri, string text)
    {
        var closed = AsWritten.Of(text);
        // What still does not parse would say again what has been said.
        if (closed.Text == text || Diagnostics.Of(closed.Text).Count > 0)
        {
            _worked[uri] = (text, []);
            return [];
        }
        List<Finding> found;
        using (_workspace.Lend(uri, closed.Text))
        {
            _formsFor.Clear();
            // What only strict mode asks is about a program that is all there.
            using var nothingMore = AskingNothingMore();
            found = Examine(uri, closed.Text);
        }

        _formsFor.Clear();
        // Nothing is worked out of what does not parse, and that is kept, so that it is not looked for again.
        _worked[uri] = (text, []);
        bool IsWritten(TextRange range) => closed.Written(range.Start) < text.Length;
        int At(int offset) => Math.Min(closed.Written(offset), text.Length);
        TextRange Moved(TextRange range) => new(At(range.Start), At(range.End));
        // An open form may not have all its parts yet, so what is wrong with how it is written is not said.
        var shape = Syntax.OfPiece(closed.Text);
        bool OfAnOpenForm(Finding f) => f.Code is "bad-form" or "wrong-arity"
            && InnermostList(shape.Top, f.Range) is { } list && closed.ReachesAdded(new TextRange(list.Start, list.End));
        return [.. found.Where(f => f.Severity <= Warning && IsWritten(f.Range) && !OfAnOpenForm(f)).Select(f => f with
        {
            Range = Moved(f.Range),
            Whole = closed.IsUnmoved(f.Range.End) ? f.Whole : null,
            Fixes = [.. f.Fixes.Where(fix => fix.Edits.All(e => closed.Written(e.End) <= text.Length))
                .Select(fix => fix with { Edits = [.. fix.Edits.Select(e => (At(e.Start), At(e.End), e.Text))] })],
            Related = [.. f.Related.Where(r => IsWritten(r.Range)).Select(r => (Moved(r.Range), r.Message))]
        })];
    }

    private static Node? InnermostList(List<Node> nodes, TextRange range) =>
        nodes.FirstOrDefault(n => n.Start <= range.Start && n.End >= range.End) is { } holder
            ? InnermostList(holder.Children, range) ?? (holder.Kind == NodeKind.List ? holder : null)
            : null;

    // A definition that takes a built-in form's name, which is allowed, but changes what the name means where the
    // definition is seen. A local says nothing unless it is called, as a parameter is often named new or types. A
    // reserved name cannot be taken at all.
    private void ShadowedForms(FileInfo file, string text, SymbolResolver resolver, List<Finding> findings, Report add)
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
            else if (Evaluator.CoreForms.Find(name) is not null && (!use.IsLocal || called.Contains(use.Range))
                     && !IsOnlyExported(name))
            {
                add(use.Range, $"'{name}' hides the built-in form '{name}' here; lisp/{name} is still the built-in one",
                    Warning, "shadowed-form");
            }
        }

        // Other files write a module's export after the module's name, so it hides the form from none of them.
        bool IsOnlyExported(string name) => file.ModuleName is not null && file.ExportList.Contains(name)
            && !resolver.Uses.Any(u => u.Name == name && !u.IsDeclaration && IsHead(text, u.Range.Start));
    }

    // The checks again on the document with its macros expanded, reporting only what lies inside an argument as written.
    private void AnalyseExpansion(Expansion expansion, string original, List<Finding> written, Report add)
    {
        if (SymbolResolver.TryCreate(expansion.Text, FormsFor(expansion.File)) is not { } resolver) return;
        var file = expansion.File;
        var syntax = Syntax.Of(expansion.Text);
        var uses = resolver.Uses.ToList();
        var byStart = uses.Where(u => u.Kind == UseKind.Code).GroupBy(u => u.Range.Start).ToDictionary(g => g.Key, g => g.First());
        void Mapped(TextRange range, string message, int severity, string code, bool unnecessary = false,
            Advice? advice = null, Func<Diagnostic?>? whole = null)
        {
            if (unnecessary || range.End <= range.Start || range.End > expansion.Map.Length) return;
            var start = expansion.Map[range.Start];
            if (start < 0)
            {
                if (code == "unknown-type" || message.StartsWith("unknown type ", StringComparison.Ordinal))
                    AtTheCall(range, message, severity, code, whole);
                return;
            }
            for (var i = range.Start; i < range.End; i++)
                if (expansion.Map[i] != start + i - range.Start) return;
            var at = new TextRange(start, start + range.End - range.Start);
            // What the written code was found to have wrong is not said again in other words.
            if (!written.Any(f => f.Code == code && f.Range == at))
                add(at, message, severity, code, advice: advice, whole: whole is null ? null : () => whole() is { } said
                    ? said with { Primary = said.Primary! with { At = PositionAt(original, at.Start), Length = at.End - at.Start } }
                    : null);
        }

        // A type that a macro writes and there is none of has no place in the document but the call.
        void AtTheCall(TextRange range, string message, int severity, string code, Func<Diagnostic?>? whole)
        {
            var origin = expansion.Origins[range.Start];
            if (origin < 0 || Syntax.Of(original).Around(origin + 1) is not { Head: { } head } call) return;
            var at = new TextRange(call.Start, call.End);
            add(at, $"{message}, in the expansion of {original[head.Start..head.End]}", severity, code,
                whole: whole is null ? null : () => whole() is { } said
                    ? said with { Primary = said.Primary! with { At = PositionAt(original, at.Start), Length = at.End - at.Start } }
                    : null);
        }

        var names = NamesOf(file, expansion.Text, syntax, uses, expansion);
        var unjudged = Unjudged(file, expansion.Text, syntax, byStart, names, name => IsOpaque(file, name));
        UndefinedNames(file, expansion.Text, syntax, resolver, uses, unjudged, Mapped, names);
        DotNetNames(file, uses, resolver, unjudged, names, Mapped);
        var lists = new SourceLists(expansion.Text);
        WrongArity(file, expansion.Text, lists, syntax, byStart, resolver, unjudged, Mapped);
        var typed = new List<Finding>();
        WrongTypes(file, expansion.Text, lists, syntax, byStart, resolver, unjudged, names, typed, [], []);
        foreach (var finding in typed)
            Mapped(finding.Range, finding.Message, finding.Severity, finding.Code!,
                advice: finding.Hint is { } hint ? new Advice(hint, (_, _) => []) : null,
                whole: Moved(finding));
    }

    // What was said of the expansion, without its places there, which are not places of the document.
    private static Func<Diagnostic?>? Moved(Finding finding) =>
        finding.Whole is not { Primary: { } primary } whole
            ? null
            : () => whole with { Primary = primary with { At = default }, Secondary = [], Fixes = [] };

    private static SourcePosition PositionAt(string text, int offset)
    {
        var (line, character) = new TextIndex(text).PositionOf(offset);
        return new SourcePosition(line + 1, character + 1);
    }

    // A use of a name that is marked with deprecate, in the file that defines it or in the language's library. Its own
    // definition may use it, and so may the deprecate form.
    private void DeprecatedNames(FileInfo file, string text, List<SymbolResolver.Use> uses, Spans opaque, Report add)
    {
        // Most often nothing that can be seen from here is deprecated, and then no use need be looked into.
        if (!Deprecation.AnyOfCore && file.Deprecations.Count == 0 && _workspace.Files.All(f => f.Deprecations.Count == 0)
            && file.Requires.All(r => _workspace.Resolve(file, r) is not { Deprecations.Count: > 0 }))
            return;

        // What is inside a form that is not looked into may mean anything, but the head of a form names what is called.
        bool Hidden(TextRange use) => opaque.Around(use) is { } span
            && !(opaque.IsForm(span) && text.AsSpan(span.Start + 1, use.Start - span.Start - 1).IsWhiteSpace());

        var looked = new Dictionary<string, (Deprecation? Deprecation, FileInfo? From)>(StringComparer.Ordinal);
        (Deprecation?, FileInfo? From) LookUp(string written)
        {
            if (looked.TryGetValue(written, out var found)) return found;
            found = _crossFile.OriginOf(file, written) is { } origin
                ? (origin.File.Deprecations.GetValueOrDefault(origin.Name), origin.File)
                : (file.Deprecations.GetValueOrDefault(written)
                   ?? (file.Named(written).Any() ? null : Deprecation.OfCore(written)), null);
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
        bool Global() => GlobalNames.Contains(replacement) && !file.Named(replacement).Any();
        bool Defines(FileInfo other) => other.Named(replacement).Any();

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

    // The parameters of an async function written here, and what it runs.
    private static (HashSet<string> Parameters, IEnumerable<Node> Body)? AsyncBody(string text, Node node)
    {
        if (node is not { Head: { } head }) return null;
        var word = text[head.Start..head.End];
        if (!DefinitionHeads.IsAsync(word)) return null;
        var (parameters, skip) = DefinitionHeads.IsLambda(word) ? (TextDefinition.FunctionParameters(text, node), 0)
            : TextDefinition.Of(text, node) is { } found ? (found.Parameters, found.Skip) : default;
        if (parameters is null) return null;

        return (parameters.Children.Skip(skip).Select(c => text[c.Start..c.End]).ToHashSet(),
            node.Children.SkipWhile(child => child.Start != parameters.Start).Skip(1));
    }

    // A statement of an async body that calls a function defined here with defn-async gives a task. As the last it is
    // what the body returns, and as any other it is dropped; either way nothing waits for it, which is seldom meant.
    // Only calls of what the file defines are known, and only the statements themselves are looked at.
    private static void UnawaitedTasks(string text, Syntax syntax, Spans opaque, Report add)
    {
        var asyncNames = new HashSet<string>();
        void Collect(List<Node> nodes)
        {
            foreach (var node in nodes.Where(n => n.IsContainer))
            {
                if (node is { Head: { } head }
                    && text[head.Start..head.End] is var word && DefinitionHeads.IsAsync(word) && !DefinitionHeads.IsLambda(word)
                    && TextDefinition.Of(text, node) is { Name: var name })
                    asyncNames.Add(text[name.Start..name.End]);
                Collect(node.Children);
            }
        }

        void Check(List<Node> nodes)
        {
            foreach (var node in nodes.Where(n => n.IsContainer))
            {
                if (opaque.Holds(new TextRange(node.Start, node.End))) continue;
                if (AsyncBody(text, node) is var (names, body))
                {
                    foreach (var statement in body)
                    {
                        if (statement is { Head: { } callee }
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

    // Whole is all there is to say, where a terminal can show more than the message. It is made where it will be shown.
    private delegate void Report(TextRange range, string message, int severity, string code, bool unnecessary = false,
        Advice? advice = null, Func<Diagnostic?>? whole = null);

    // What every pass leaves alone: all of a form that is not looked into, and the arguments of a name that may be a macro
    // or a form that cannot be read.
    private Spans Unjudged(FileInfo file, string text, Syntax syntax, Dictionary<int, SymbolResolver.Use> byStart,
        ProgramNames names, Func<string, bool> opaque)
    {
        var found = new Spans();
        Find(syntax.Top);
        return found;

        void Find(List<Node> nodes)
        {
            foreach (var node in nodes.Where(n => n.IsContainer))
            {
                if (node is { Head: { } head })
                {
                    var word = Word(text, head);
                    var local = byStart.TryGetValue(head.Start, out var use) && use.IsLocal;
                    // A local by the name of a question is called as any function is.
                    if (opaque(word) && !(local && IsQuestion(file, word)))
                    {
                        found.Add(new TextRange(node.Start, node.End));
                        continue;
                    }

                    if (!local && MayBeUnread(word, names))
                    {
                        found.Add(new TextRange(head.End, node.End), wholeForm: false);
                        continue;
                    }
                }

                Find(node.Children);
            }
        }
    }

    private static Func<string, bool> Remembered(Func<string, bool> ask)
    {
        var said = new Dictionary<string, bool>(StringComparer.Ordinal);
        return name => said.TryGetValue(name, out var found) ? found : said[name] = ask(name);
    }

    // Where not every name can be told, one that is nothing else may be a macro of what cannot be read.
    private bool MayBeUnread(string name, ProgramNames names) =>
        names.Unread.Contains(name)
        || !names.Complete && !names.Known.Contains(name) && !Evaluator.IsReserved(name) && !IsNotPlain(name)
        && !ClauseWords.Contains(name) && !GlobalNames.Contains(Evaluator.Unprefixed(name))
        && Evaluator.SpecialFormOf(Evaluator.Unprefixed(name)) is null;

    private bool IsUserMacro(FileInfo file, string name) =>
        _crossFile.OriginOf(file, name) is { File.IsBuiltIn: false } origin
        && origin.File.Named(origin.Name).Where(d => d.SymbolKind != 6).ToList() is { Count: > 0 } defined
        && defined.All(d => d.Form == "defmacro");

    private bool RunsItsArguments(FileInfo file, string name) =>
        name is "fstr" or "$" && _crossFile.OriginOf(file, name) is not { File.IsBuiltIn: false };

    // A macro that says how it is written, and that cannot be seen through by expanding it, is read by what it says.
    private bool IsReadByShape(FileInfo file, string name) =>
        ProgramShape(file, name) is { } shape
        // With types, what is written is judged by them, and nothing need be expanded.
        && (shape.Typing is { TypesParts: true } || FindTemplate(file, name, []) is null);

    private bool IsQuestion(FileInfo file, string name) =>
        name is "check" or "infer" or "unknowns" or "strict-check" && _crossFile.OriginOf(file, name) is null;

    private bool IsOpaque(FileInfo file, string name)
    {
        if (OpaqueHeads.Contains(name)) return true;
        // What is asked about is not run, so a mistake in it is not one of the program's.
        // The language's own macros are read as they are in a file.
        if (Session?.TryLookup(name, out var held) == true && held is MacroValue && !Evaluator.IsLibrarys(name, held)) return true;
        if (IsQuestion(file, name)) return true;
        if (IsReadByShape(file, name)) return false;
        if (file.Named(name).Any(d => d.Form == "defmacro")) return true;
        // What is written in a built-in macro, such as an expression of f/where, is checked as any code is.
        if (_crossFile.OriginOf(file, name) is { File.IsBuiltIn: false } origin && origin.File.Named(origin.Name).Any(d => d.Form == "defmacro"))
            return true;
        return Evaluator.Describe(name) is ("macro", _) && !UnderstoodMacros.Contains(name) && MacroShapes.OfLibrary(name) is null;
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

        Bring(file);
        // A module that loads a file does not share its own names with it.
        foreach (var loader in SharingLoaders(file))
        {
            known.UnionWith(loader.Definitions.Select(d => d.Name));
            // Its macros are not read from here, so what is written in a call of one is not judged.
            unread.UnionWith(loader.Definitions.Where(d => d.Form == "defmacro").Select(d => d.Name));
            Bring(loader);
        }

        known.UnionWith(ImportedNames(text, syntax.Top));
        known.UnionWith(ProtocolText.All(text, syntax).Keys);
        // The words that the expressions of a data frame's verbs are written with.
        if (FrameRequires(file).Any()) known.UnionWith(["col", "desc", "lit", "sum", "mean", "median", "n-distinct"]);
        return new ProgramNames(known, complete, unread);

        // What the requires and loads of a file put within its reach.
        void Bring(FileInfo from)
        {
            foreach (var require in from.Requires)
            {
                known.UnionWith(require.Refer.Select(r => r.Local));
                var plain = require.Alias is null && require.Refer.Count == 0 && !require.IsLoad;
                // Without a file to read, a require that names what it brings in is still understood; a plain one is not.
                if (_workspace.Resolve(from, require) is not { } module)
                {
                    if (plain) complete = false;
                    unread.UnionWith(require.Refer.Select(r => r.Local));
                    continue;
                }

                if (plain && module.ModuleName is null) known.UnionWith(module.Exports);
            }

            // What loaded files define is known if every load can be followed; any other load brings in definitions that cannot be.
            if (_crossFile.LoadedNames(from) is { } loaded) known.UnionWith(loaded);
            else complete = false;
        }
    }

    private void UndefinedNames(FileInfo file, string text, Syntax syntax, SymbolResolver resolver, List<SymbolResolver.Use> uses, Spans opaque, Report add, ProgramNames names)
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
        var values = new Lazy<HashSet<int>>(() => ValuePositions(file, text, resolver));
        foreach (var use in uses.Where(u => !u.IsLocal && !u.IsDeclaration && u.Kind == UseKind.Code))
        {
            var name = use.Name;
            if (!opaque.Holds(use.Range) && !known.Contains(name) && IsCapitalised(name))
            {
                Capitalised(file, use, values, () => AdviseName(file, name, use.Range, syntax, resolver, known), add);
                continue;
            }

            if (!opaque.Holds(use.Range) && Specialised(file, name, use.Range, known, add)) continue;
            if (!opaque.Holds(use.Range) && IsTypeName(file, name) && values.Value.Contains(use.Range.Start))
            {
                AddTypeAsValue(use.Range, name, add);
                continue;
            }

            // Before the names that are let be, which take -> and a record's name inside another.
            if (!opaque.Holds(use.Range) && !known.Contains(name) && Session?.TryLookup(name, out _) != true
                && RecordMeant(file, name) is { } record)
            {
                add(use.Range, $"'{name}' is not defined", Warning, "undefined-symbol",
                    advice: new Advice($"A record's constructor is its name, as in ({record} ...).", (_, _) => []));
                continue;
            }

            if (known.Contains(name) || Session?.TryLookup(name, out _) == true || ClauseWords.Contains(name) || GlobalNames.Contains(Evaluator.Unprefixed(name))
                || usesWebHost && WebHost.Names.Contains(name) || IsNotPlain(name) || typeNames.Any(name.Contains)) continue;
            if (opaque.Holds(use.Range)) continue;
            if (resolver.ExtendedProtocol(use.Range.Start) is { } protocol
                && _crossFile.ProtocolMethod(file, protocol, name) is not null)
                continue;
            // A pattern may be named by a type, or by a defpattern of any file, so what starts one is not judged.
            if (resolver.IsPatternHead(use.Range.Start)) continue;
            add(use.Range, $"'{name}' is not defined", Warning, "undefined-symbol",
                advice: AdviseName(file, name, use.Range, syntax, resolver, known));
        }
    }

    // The record that ->name or map->name is written for, as Clojure names its constructors, or null.
    private string? RecordMeant(FileInfo file, string name)
    {
        var record = name.StartsWith("->", StringComparison.Ordinal) ? name[2..]
            : name.StartsWith("map->", StringComparison.Ordinal) ? name[5..]
            : "";
        if (record.Length == 0) return null;
        var origin = _crossFile.OriginOf(file, record);
        var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, record);
        return defining.Named(own).Any(d => d.Form == "defrecord") ? record : null;
    }

    // A union, an enum, an interface, an exception or a class, none of which holds a value by its name.
    private bool IsTypeName(FileInfo file, string name) =>
        _crossFile.OriginOf(file, name) is { File.IsBuiltIn: false } origin
        && Session?.TryLookup(name, out _) != true
        && _crossFile.IsExportOf(origin.File, origin.Name, CrossFile.IsTypeOnly);

    // A name such as Box, which in lower case would be a variable.
    private static bool IsCapitalised(string name) =>
        name.Length > 0 && char.IsUpper(name[0]) && name.All(c => char.IsLetterOrDigit(c) || c is '-' or '?' or '!');

    // A capitalised name may be a type of .NET's or of the program's, so it is only judged where it has to be a value,
    // and nothing that is known has the name.
    private void Capitalised(
        FileInfo file, SymbolResolver.Use use, Lazy<HashSet<int>> values, Func<Advice?> near, Report add)
    {
        var name = use.Name;
        if (!values.Value.Contains(use.Range.Start)
            || Session?.TryLookup(name, out _) == true || DotNet.TryFindWritten(name, out _)
            || Evaluator.IsAliasWithoutRunning(name, Session)
            || Evaluator.TypeWithoutRunning(new Symbol(name), Session) is not null)
            return;

        // Where no module that is required exports it, a file that defines it may be one that gives it to this one.
        if (PlainExporter(file, name) is null && _workspace.Files.Any(f => f.Named(name).Any())) return;
        add(use.Range, $"'{name}' is not defined", Warning, "undefined-symbol", advice: near());
    }

    // A module that a plain require brings in, which exports a name that the file then cannot write alone.
    private FileInfo? PlainExporter(FileInfo file, string name) => file.Requires
        .Where(r => r.Alias is null && r.Refer.Count == 0 && !r.IsLoad)
        .Select(r => _workspace.Resolve(file, r)).OfType<FileInfo>()
        .FirstOrDefault(m => m.ModuleName is not null && m.ExportList.Contains(name));

    private static void AddTypeAsValue(TextRange range, string name, Report add) =>
        add(range, $"'{name}' is a type, and has no value", Warning, "undefined-symbol",
            advice: new Advice("Write a value of the type. The type's own name goes after :type, or where a form such "
                + "as expect takes a type.", static (_, _) => []));

    // Where a name is certainly evaluated: an argument of a function, or what def gives a name. A form or a macro may
    // take a type where it is written.
    private HashSet<int> ValuePositions(FileInfo file, string text, SymbolResolver resolver)
    {
        var isFunction = Remembered(name => _crossFile.OriginOf(file, name) is { } origin
            ? origin.File.Named(origin.Name).Any()
              && origin.File.Named(origin.Name).All(d => d.Form is "defn" or "defn-async")
            : Evaluator.SpecialFormOf(name) is null
              && Evaluator.ValueWithoutRunning(name) is BuiltinFunction or ClosureValue or GenericFunction);
        var found = new HashSet<int>();
        var index = new TextIndex(text);
        foreach (var (form, headIsLocal, _, _) in resolver.Calls)
        {
            if (headIsLocal || form is not { IsEmpty: false, First: Symbol { Package: null } head }) continue;
            var arguments = head.Name == "def" ? form.Skip(2)
                : head.Name is "defn" or "defn-async" && form.Count > DefnLayout.ParametersAt(form)
                    ? form.Skip(DefnLayout.BodyAt(form))
                : isFunction(head.Name) ? form.Rest : [];
            foreach (var argument in arguments.OfType<Symbol>())
                if (argument.Position.IsKnown) found.Add(index.Offset(argument.Position));
        }

        foreach (var alone in new SourceLists(text).Forms.OfType<Symbol>())
            if (alone.Position.IsKnown) found.Add(index.Offset(alone.Position));

        return found;
    }

    // Name<Type>, where Name is a generic .NET method that the program has a name for: the name is known, so what may be
    // wrong is a type argument. A name with a dot may be of an assembly that is not loaded here.
    private bool Specialised(FileInfo file, string name, TextRange use, HashSet<string> known, Report add)
    {
        if (!TypeNames.TrySplitGeneric(name, out var definition, out var arguments)) return false;
        var bare = definition[..definition.IndexOf('<')];
        // A function that the file writes is not a .NET method, and takes no type arguments.
        if (!known.Contains(bare) || file.Named(bare).Any(d => d.Form is "defn" or "defn-async" or "defmacro"))
            return false;

        foreach (var argument in arguments)
        {
            if (argument.IndexOfAny(['.', '/', '<', '[']) >= 0 || known.Contains(argument)
                || DotNet.TryFindArgument(argument, out _) || TypeAliases.Open(argument) is not null
                || Session?.TryLookup(argument, out _) == true || Evaluator.IsAliasWithoutRunning(argument, Session)) continue;
            add(use, $"no type is named {argument}", Error, "unknown-type", advice: AdviseType(argument));
        }

        return true;
    }

    // The names that (import Namespace.Type), (import Type :as name) and (import (Namespace Type...)) give to types, wherever they are written.
    // (import Namespace) brings in no name, only extension methods.
    private static IEnumerable<string> ImportedNames(string text, List<Node> nodes)
    {
        foreach (var node in nodes.Where(n => n.IsContainer))
        {
            if (node.Children is [{ Kind: NodeKind.Atom } head, ..] && Evaluator.Unprefixed(Word(text, head)) == "import")
            {
                if (node.Children is [_, _, { Kind: NodeKind.Atom } key, { Kind: NodeKind.Atom } alias] && Word(text, key) == ":as")
                    yield return Word(text, alias);
                else if (node.Children is [_, { Kind: NodeKind.Atom } whole] && TypeAliases.OfType(Word(text, whole)) is var (name, _))
                    yield return name;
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
        Dictionary<int, SymbolResolver.Use> byStart, SymbolResolver resolver, Spans opaque)
    {
        var userMacro = Remembered(name => IsUserMacro(file, name));
        IEnumerable<(Node, SymbolResolver.Use)> Visit(List<Node> nodes, string? parentHead, bool parentIsStep)
        {
            for (var place = 0; place < nodes.Count; place++)
            {
                var node = nodes[place];
                if (!node.IsContainer) continue;
                var clause = IsClausePlace(parentHead, place, parentIsStep);
                var head = node is { Head: { } h } ? h : null;
                if (opaque.Around(new TextRange(node.Start, node.End)) is { } span)
                {
                    if (span.Start == node.Start && opaque.IsForm(span) && head is not null && !clause
                        && byStart.TryGetValue(head.Start, out var macro) && !macro.IsLocal && !macro.IsDeclaration
                        && userMacro(macro.Name) && !HasSplice(text, node))
                        yield return (node, macro);
                    continue;
                }

                if (head is not null && !clause
                    && byStart.TryGetValue(head.Start, out var use) && !use.IsDeclaration && !HasSplice(text, node)
                    && !resolver.IsNotACall(node.Start))
                    yield return (node, use);
                var isStep = clause && parentHead is not null && IsThread(parentHead);
                foreach (var inner in Visit(node.Children, head is null ? null : text[head.Start..head.End], isStep))
                    yield return inner;
            }
        }

        return Visit(syntax.Top, null, false);
    }

    // The (throws? ...) of a test, whose calls are meant to be wrong. Their names are still looked at, as a misspelled
    // one would pass the test.
    private Spans ExpectedToThrow(FileInfo file, string text, Syntax syntax) => new(Forms(text, syntax.Top,
        Remembered(word => _crossFile.OriginOf(file, word) is { Name: "throws?", File.ModuleName: "lispish.testing" })));

    private void WrongArity(FileInfo file, string text, SourceLists lists, Syntax syntax,
        Dictionary<int, SymbolResolver.Use> byStart, SymbolResolver resolver, Spans opaque, Report add)
    {
        var syntaxOf = new Dictionary<string, Syntax> { [file.Uri] = syntax };
        void Wrong(TextRange range, string subject, string count, int given, Func<Diagnostic?> whole)
        {
            var takes = Evaluator.CountOfArguments(count);
            add(range, $"{subject} takes {takes} but is given {given}", Warning, "wrong-arity", whole: () =>
                whole() is not { } said ? null
                : said.Headline is not null ? said
                : said with { Headline = $"{subject.Replace('\'', '`')} takes {takes}, not {given}" });
        }

        var thrown = ExpectedToThrow(file, text, syntax);
        foreach (var (call, use) in CallSites(file, text, syntax, byStart, resolver, opaque))
        {
            // Counted as it is read, as a set or a vector is more than one node of the syntax tree.
            if (thrown.Holds(new TextRange(call.Start, call.End))
                || SignaturesOfCallee(file, text, use, resolver, syntaxOf, builtIns: false) is not { } callee
                || lists.At(call.Start) is not { } written)
                continue;
            if (Misread(callee)) continue;
            if (callee.Signatures.Any(s => s.Accepts(written.Count - 1)))
            {
                // With more than one definition, which keywords are taken depends on which of them runs.
                if (callee is { Signatures: [var only], Kind: not (null or "defrecord") })
                    WrongKeywords(text, use.Name, [.. only.Words], written,
                        callee.Definition is { } at && lists.At(at) is { } defined ? DefinedAt(defined) : default, add);
                continue;
            }

            // A macro is not given a (:meta ...) that would be one argument too many.
            if (callee.Kind == "defmacro" && written.Rest.ToArray() is var arguments && arguments.Any(MetaClause.Is)
                && callee.Signatures.Any(s => s.Accepts(arguments.Count(a => !MetaClause.Is(a)))))
                continue;

            var given = written.Count - 1;
            var subject = SubjectOf(callee.Kind, callee.Name, use.Name);
            // A name defined more than once may have been given any of its definitions by the time a call runs.
            var count = Range(callee.Signatures);
            Wrong(new TextRange(call.Start, call.End), subject, count, given, () =>
            {
                if (callee.Signatures is not [var parameters] || callee.Kind is null)
                    return Unwritten(subject, count, given, written.Position);
                var (required, most) = parameters.Arity;
                var definition = callee.Definition is { } start ? lists.At(start) : null;
                return Evaluator.ArityDiagnostic(subject, callee.Name,
                    $"({string.Join(' ', parameters.Words.Select(Written).Prepend(callee.Name))})", required, most,
                    definition is null ? default : DefinedAt(definition), given, written.Position);
            });
        }

        // The functions of the core library.
        var skipped = new Spans(Forms(text, syntax.Top, NotCalls.Contains).Concat(FrameVerbs(file, text, syntax.Top)));
        foreach (var (call, use) in CallSites(file, text, syntax, byStart, resolver, opaque))
        {
            if (use.IsLocal || skipped.Holds(new TextRange(call.Start, call.End)) || thrown.Holds(new TextRange(call.Start, call.End))
                || file.Named(use.Name).Any() || _crossFile.OriginOf(file, use.Name) is not null
                || Evaluator.CoreArity(use.Name, Session) is not var (required, most)
                || lists.At(call.Start) is not { } written)
                continue;
            var given = written.Count - 1;
            if (given >= required && given <= most)
            {
                if (Session is not null && Evaluator.ValueWithoutRunning(use.Name, Session) is ClosureValue { KeyCount: > 0 } keyed)
                    WrongKeywords(text, use.Name,
                        [.. keyed.Parameters.Take(keyed.FirstKeyIndex), "&key", .. keyed.Parameters.Skip(keyed.FirstKeyIndex)],
                        written, default, add);
                continue;
            }

            var (subject, count) = ($"The function {use.Name}", Evaluator.ArgumentRange(required, most));
            Wrong(new TextRange(call.Start, call.End), subject, count, given,
                () => Evaluator.CoreArityDiagnostic(written, use.Name, Session) ?? Unwritten(subject, count, given, written.Position));
        }

        // A step of a thread is a call with one more argument than is written in it.
        var index = new TextIndex(text);
        foreach (var (form, headIsLocal, _, _) in resolver.Calls)
        {
            if (headIsLocal || form is not { Count: > 2, First: Symbol { Position.IsKnown: true } thread }
                || !IsThread(thread.Name)
                || file.Named(thread.Name).Any())
                continue;
            var at = index.Offset(form.Position);
            var whole = new TextRange(at, Parser.EndOfExpression(text, at) ?? at + 1);
            if (opaque.Holds(whole) || skipped.Holds(whole) || thrown.Holds(whole)) continue;
            foreach (var (head, call, _) in Steps(form))
            {
                if (head is not Symbol { Position.IsKnown: true } function) continue;
                var start = index.Offset(function.Position);
                // What is spliced in may be any number of arguments.
                if (!byStart.TryGetValue(start, out var use) || use.IsLocal
                    || call.Any(a => a is List { IsEmpty: false, First: Symbol { Name: "unquote-splicing" } }))
                    continue;
                var given = call.Count - 1;
                string subject, count;
                if (SignaturesOfCallee(file, text, use, resolver, syntaxOf, builtIns: false) is { } callee)
                {
                    if (Misread(callee) || callee.Signatures.Any(s => s.Accepts(given))) continue;
                    (subject, count) = (SubjectOf(callee.Kind, callee.Name, use.Name), Range(callee.Signatures));
                }
                else
                {
                    if (file.Named(use.Name).Any() || _crossFile.OriginOf(file, use.Name) is not null
                        || Evaluator.CoreArity(use.Name, Session) is not var (required, most)
                        || given >= required && given <= most)
                        continue;
                    (subject, count) = ($"The function {use.Name}", Evaluator.ArgumentRange(required, most));
                }

                Wrong(new TextRange(start, start + function.Name.Length), subject, count, given,
                    () => Unwritten(subject, count, given, function.Position));
            }
        }

        foreach (var member in MemberCalls(file, text, syntax, opaque, syntaxOf))
        {
            var given = member.Arguments.Count;
            if (thrown.Holds(new TextRange(member.Call.Start, member.Call.End)) || member.Signatures.Any(s => s.Accepts(given)))
                continue;
            var count = Range(member.Signatures);
            var subject = $"'{member.Name}'";
            Wrong(new TextRange(member.Call.Start, member.Call.End), subject, count, given,
                () => lists.At(member.Call.Start) is { } written
                    ? Unwritten(subject, count, given, written.Position)
                    : null);
        }
    }

    // A :returns among the parameters, which is reported where it is written, is counted as parameters would be.
    private static bool Misread(Callee callee) => callee.Signatures.Any(s => s.Words.Contains(":returns"));

    private static string SubjectOf(string? kind, string? name, string written) => kind switch
    {
        "defmacro" => $"The macro {name}",
        "defrecord" => $"The record {name}",
        null => $"'{written}'",
        _ => $"The function {name}"
    };

    // A keyword, written as one, that the function does not take, or that it is given twice.
    private static void WrongKeywords(
        string text, string name, List<string> parameters, List call, SourcePosition definedAt, Report add)
    {
        var marker = parameters.IndexOf("&key");
        if (marker < 0) return;
        var positional = parameters.Take(marker).Count(p => !p.StartsWith('&'));
        var known = parameters.Skip(marker + 1).Select(p => p.TrimStart('(', '[').Split((char[])[' ', ',', '\t', '\r', '\n', ']', ')'])[0]).ToArray();
        var arguments = call.Rest.ToArray();
        TextIndex? index = null; // made only where there is something to say
        var given = new HashSet<string>();
        for (var i = positional; i < arguments.Length; i += 2)
        {
            if (arguments[i] is not KeywordValue { Name: var keyword, Position: var at } || !at.IsKnown) continue;
            var unknown = !known.Contains(keyword);
            if (!unknown && given.Add(keyword)) continue;
            var start = (index ??= new TextIndex(text)).Offset(at);
            var range = new TextRange(start, start + keyword.Length + 1);
            if (unknown)
            {
                var near = Suggest.Similar(keyword, known).Select(k => ":" + k).ToList();
                var said = Evaluator.UnknownKeywordDiagnostic(name, keyword, known, at, definedAt);
                add(range, Evaluator.UnknownKeywordMessage(name, keyword, known),
                    Warning, "wrong-keyword", advice: new Advice(said.Hint, Advice.Renames(":" + keyword, near)),
                    whole: () => said);
            }
            else
            {
                var said = Evaluator.GivenTwiceDiagnostic(keyword, at);
                add(range, Evaluator.GivenTwiceMessage(name, keyword), Warning, "wrong-keyword",
                    advice: new Advice(said.Hint, (source, written) => Removal(source, written, keyword)),
                    whole: () => said);
            }
        }
    }

    // Takes out a keyword and the value after it, with the space before them.
    private static IEnumerable<DocumentFix> Removal(string text, TextRange keyword, string name)
    {
        var value = keyword.End;
        while (value < text.Length && (char.IsWhiteSpace(text[value]) || text[value] == ',')) value++;
        if (Parser.EndOfExpression(text, value) is not { } end) return [];
        var start = keyword.Start;
        while (start > 0 && char.IsWhiteSpace(text[start - 1])) start--;
        // A line break that ends a comment has to stay.
        var line = text.LastIndexOf('\n', Math.Max(start - 1, 0)) + 1;
        if (text.AsSpan(line, start - line).Contains(';') && text.IndexOf('\n', start) is >= 0 and var end2
            && end2 < keyword.Start)
            start = end2 + 1;
        return [new DocumentFix($"Remove the second :{name}", Confidence.Suggestion, [(start, end, "")])];
    }

    // What is said where there is no one way of writing the call to show.
    private static Diagnostic Unwritten(string subject, string count, int given, SourcePosition at) =>
        new("Wrong number of arguments")
        {
            Primary = new Label(at, $"{Evaluator.CountOfArguments($"{given}")} given"),
            Text = $"{subject} takes {Evaluator.CountOfArguments(count)}."
        };

    // A parameter as running writes it, however it is spaced here.
    private static string Written(string parameter) =>
        string.Join(' ', Parser.ParseAll(parameter).Select(p => BindingList.Deep(p).ToSyntax()));

    // Where running a call would say that what it calls was defined. An async function says nowhere.
    private static SourcePosition DefinedAt(List definition) =>
        definition.ToArray() switch
        {
            // define-async says nowhere when it is run.
            [Symbol { Name: var head }, List signature, ..] when DefinitionHeads.IsDefine(head) && !DefinitionHeads.IsAsync(head)
                && !TypeSyntax.IsTypedDef(head, signature) =>
                signature.Position,
            [Symbol { Name: var head }, _, List { Count: >= 2 } lambda] when DefinitionHeads.IsDefine(head) && !DefinitionHeads.IsAsync(head) =>
                lambda[1].Position,
            [Symbol { Name: var head }, _, _, ..] when DefinitionHeads.IsDefn(head) && definition.Count > DefnLayout.ParametersAt(definition) =>
                definition[DefnLayout.ParametersAt(definition)].Position,
            [Symbol { Name: "defmacro" }, _, ..] when MetaClause.Take(definition, 2).Left is [_, _, var parameters, ..] => parameters.Position,
            [Symbol { Name: "defrecord" or "defgeneric" }, ..] => definition.Position,
            _ when DistinctTypes.Is(definition) => definition.Position,
            _ => default
        };

    private static IEnumerable<RequireInfo> FrameRequires(FileInfo file) =>
        FrameVerbNames.Of(file.Requires);

    // The calls of the verbs of data frames, in whose expressions words such as count are the verbs' own.
    private static IEnumerable<TextRange> FrameVerbs(FileInfo file, string text, List<Node> nodes, Func<string, bool>? judged = null)
    {
        var required = FrameRequires(file).ToList();
        if (required.Count == 0) return [];
        var referred = required.SelectMany(r => r.Refer.Select(x => x.Local)).ToHashSet();
        return Forms(text, nodes, word => (referred.Contains(word)
            || required.Any(r => r.Alias is { } alias && word.StartsWith(alias + "/", StringComparison.Ordinal)))
            && judged?.Invoke(word) != true);
    }

    // How few and how many arguments a list of parameters takes: what follows &optional may be left out, and after
    // &key or a rest marker there is no most.
    // How many arguments any of the lists of parameters takes: "2", "1 to 2", or "0 or 2" for those that differ.
    private static string Range(List<CallSignature> signatures)
    {
        var ranges = signatures.Select(signature =>
        {
            var (required, most) = signature.Arity;
            return Evaluator.ArgumentRange(required, most);
        }).Distinct().ToList();
        return ranges is [var one] ? one
            : string.Join(", ", ranges[..^1].Select(Numbered)) + " or " + Numbered(ranges[^1]);

        static string Numbered(string range) => range == "no" ? "0" : range;
    }

    // The record that a predicate (name?) belongs to, in the same file.
    private static Definition? RecordMember(FileInfo file, string name) =>
        name is [.., '?'] && !file.Named(name).Any()
            ? file.Named(name[..^1]).FirstOrDefault(d => d.Form == "defrecord")
            : null;

    private static bool HasSplice(string text, Node call) =>
        call.Children.Skip(1).Any(c => UnquoteOf(text, c) == Unquote.Splice);

    // What a name calls, where it is known and written out with its parameters, which there is one list of for each
    // definition that the name has. Kind is the form that defined it, or null where no one form says how it is called,
    // and Definition is where the one definition of it in this file starts.
    private sealed record Callee(List<CallSignature> Signatures, string? Kind, string Name, int? Definition = null);

    private Callee? SignaturesOfCallee(FileInfo file, string text, SymbolResolver.Use use, SymbolResolver resolver,
        Dictionary<string, Syntax> syntaxOf, bool builtIns)
    {
        CallSignature? signature = null;
        if (use.IsLocal)
        {
            if (resolver.Resolve(use.Range.Start)?.Declaration is not { } declaration) return null;
            var inner = syntaxOf[file.Uri].Around(declaration.Range.Start + 1);
            var form = inner?.Children.FirstOrDefault()?.Start == declaration.Range.Start ? inner.Parent : inner;
            if (form is null || form.Children.Count < 2 || text[form.Children[0].Start..form.Children[0].End] is var word && (!DefinitionHeads.IsDefinition(word) || word == "define-async")
                || form.Children[1].Start != (inner == form ? declaration.Range.Start : inner!.Start))
                return null;
            signature = SignatureOfForm(text, form, use.Name);
            return signature is null ? null : new Callee([signature], "define", use.Name, form.Start);
        }
        else if (_crossFile.OriginOf(file, use.Name) is null && RecordMember(file, use.Name) is not null)
            return new Callee([CallSignature.Of(use.Name, ["(record)"])], null, use.Name);
        else if (_crossFile.OriginOf(file, use.Name) is null && !file.Named(use.Name).Any()
                 && ProtocolText.All(text, syntaxOf[file.Uri]).TryGetValue(use.Name, out var protocol))
            return new Callee([CallSignature.Of(use.Name, ParameterNames(text, protocol.Parameters, 0))], "defprotocol", use.Name);
        else if (_crossFile.OriginOf(file, use.Name) is { } origin)
        {
            var named = origin.File.Named(origin.Name).Where(d => d.SymbolKind != 6).ToList();
            if (named.Count == 0 || named.Any(d => d.Broken || !DefinitionHeads.IsDefinition(d.Form)
                    && d.Form is not ("defgeneric" or "defrecord" or "defmacro")
                    || DefinitionHeads.IsDefine(d.Form) && !DefinitionHeads.IsAsync(d.Form) && d.SymbolKind != 12)) return null;
            if (!syntaxOf.TryGetValue(origin.File.Uri, out var other)) syntaxOf[origin.File.Uri] = other = Syntax.Of(origin.File.Text);
            var found = new List<CallSignature>();
            foreach (var definition in named)
            {
                var form = other.Top.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start == definition.Start);
                if (form is null || SignatureOfForm(origin.File.Text, form, definition.Name) is not { } each) return null;
                found.Add(each);
            }

            // What the language's modules define has no place to point at, and is named as the program names it.
            var builtIn = origin.File.IsBuiltIn;
            return new Callee(found, named.Select(d => d.Form).Distinct().Count() == 1 ? named[0].Form : null,
                builtIn ? use.Name : origin.Name,
                named is [var one] && origin.File.Uri == file.Uri ? one.Start : null);
        }

        if (signature is null && builtIns && !use.IsLocal && _crossFile.OriginOf(file, use.Name) is null
            && Evaluator.FormOf(use.Name) is null)
            signature = Evaluator.SignaturesOf(use.Name) is [var first, ..] ? first : null;
        return signature is null ? null : new Callee([signature], null, use.Name);
    }

    // A module exports only the names in its export list, so with none (or an empty one) every definition is private.
    // A file that is not a module has all its definitions global. Only what is called by its name is judged: a class,
    // interface or exception may be reached from .NET code, and a generic function is called through its methods.
    private static void UnusedDefinitions(FileInfo file, SymbolResolver resolver, Report add)
    {
        if (file.ModuleName is null) return;
        bool Used(string name) => resolver.Globals(name).Any(o => !o.IsDeclaration);
        foreach (var definition in file.Definitions.Where(d => d.Form is "define" or "def" or "defn" or "defn-async" or "defmacro" or "defrecord"
                     && !d.Name.StartsWith('_') && d.Name != "main" && !file.ExportList.Contains(d.Name)))
        {
            if (file.Named(definition.Name).Count() != 1 || Used(definition.Name)) continue;
            // A record is also used through its predicate.
            if (definition.Form == "defrecord" && resolver.Uses.Any(u => !u.IsLocal && !u.IsDeclaration
                    && u.Name == definition.Name + "?"))
                continue;
            add(new TextRange(definition.NameStart, definition.NameEnd), $"'{definition.Name}' is defined but never used",
                Hint, "unused", unnecessary: true);
        }
    }
}

internal sealed partial class Server
{
    // After a value that is written out and converted on the way in, what it arrives as.
    private static void AddConversionHints(string text, TextIndex index, List<Node> arguments, CallSignature signature,
        int from, int to, Conversions conversions, JsonArray result)
    {
        var takers = signature.Parameters.Where(p => p.Kind == ParameterKind.Positional).ToList();
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            var taker = i < takers.Count ? takers[i] : i > 0 ? KeyedBy(arguments[i - 1]) : null;
            if (taker is null || argument.Kind != NodeKind.Atom && argument.Kind != NodeKind.String || argument.Start < from || argument.Start > to
                || taker.Type is not { } type || ConvertedTo(taker, type, text[argument.Start..argument.End], conversions) is not { } arrives)
                continue;
            var (line, character) = index.PositionOf(argument.End);
            result.Add(new JsonObject
            {
                ["position"] = Diagnostics.Position(line, character),
                ["label"] = "\u2192 " + arrives,
                ["tooltip"] = $"{text[argument.Start..argument.End]} is converted to {arrives} as it is passed.",
                ["kind"] = 1,
                ["paddingLeft"] = true
            });
        }

        Parameter? KeyedBy(Node word) => signature.Parameters.FirstOrDefault(p => p.Kind == ParameterKind.Key
            && text.AsSpan(word.Start, word.End - word.Start) is [':', .. var name] && name.SequenceEqual(p.Name.TrimEnd()));
    }

    private static string? ConvertedTo(Parameter parameter, TypeExpr type, string written, Conversions conversions)
    {
        try
        {
            return parameter.Admission is { } admission && Parser.ParseAll(written) is [var value] && TypeSyntax.IsLiteral(value)
                ? Evaluator.ConvertedTo(value, type, admission, conversions)
                : null;
        }
        catch (Exception e) when (e is ParseException or EvalException)
        {
            return null;
        }
    }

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
        var uses = resolver.Uses.ToList();
        var opaque = Unjudged(file, text, syntax, byStart, NamesOf(file, text, syntax, uses, expansion: null), name => IsOpaque(file, name));
        var syntaxOf = new Dictionary<string, Syntax> { [file.Uri] = syntax };

        var calls = new List<(List<Node> Arguments, List<CallSignature> Signatures)>();
        foreach (var (call, use) in CallSites(file, text, syntax, byStart, resolver, opaque))
            if (SignaturesOfCallee(file, text, use, resolver, syntaxOf, builtIns: true) is { } callee)
                calls.Add(([.. call.Children.Skip(1)], callee.Signatures));
        foreach (var member in MemberCalls(file, text, syntax, opaque, syntaxOf)) calls.Add((member.Arguments, member.Signatures));

        var conversions = JudgingConversions(file);
        foreach (var (arguments, signatures) in calls)
        {
            // With several definitions, the one that takes this many arguments; a single one is hinted however many are given.
            var names = signatures.Count == 1 ? signatures[0] : signatures.FirstOrDefault(s => s.Accepts(arguments.Count));
            if (names is null) continue;
            AddConversionHints(text, index, arguments, names, from, to, conversions, result);
            var words = names.Words;
            for (var i = 0; i < arguments.Count && i < words.Count; i++)
            {
                var name = words[i];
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

        foreach (var (declaration, type) in WorkedOut(uri, text))
        {
            if (declaration < from || declaration > to || resolver.Resolve(declaration) is not { Declaration: { } name }) continue;
            var (line, character) = index.PositionOf(name.Range.End);
            result.Add(new JsonObject
            {
                ["position"] = Diagnostics.Position(line, character),
                ["label"] = ": " + Unify.Show(type),
                ["kind"] = 1 // type
            });
        }

        return result;
    }
}
