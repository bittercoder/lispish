namespace Lispish.LanguageServer;

// What fails every time it runs, and can be told from the text: special forms of the wrong shape, await where nothing can
// wait, a require of what is not there, and another Lisp's way of defining a function.
internal sealed partial class Server
{
    // Forms whose lists are names, fields, patterns or signatures, not calls.
    private static readonly HashSet<string> NotCalls =
    [
        "defrecord", "defunion", "defclass", "definterface", "defprotocol", "defgeneric", "defmethod", "defexception",
        "extend", "reify", "defserver", "flow", "pipeline", "import", "module", "require", "quote",
        "quasiquote", "lambda", "async-lambda"
    ];

    // The ranges of the lists that start with one of some words. A lambda's parameters are not a call, though its body has
    // calls, so only the parameter list is given for it.
    private static IEnumerable<TextRange> Forms(string text, List<Node> nodes, Func<string, bool> wanted)
    {
        foreach (var node in nodes.Where(n => n.Kind == NodeKind.List))
        {
            if (node.Children is [{ Kind: NodeKind.Atom } head, ..] && Word(text, head) is var word && wanted(word))
            {
                if (word is "lambda" or "async-lambda")
                {
                    if (node.Children.Count > 1) yield return new TextRange(node.Children[1].Start, node.Children[1].End);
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

    // What running a form would refuse of how it is written, for each list that stands where code does. The resolver
    // says which those are, and each form's own check says what is wrong, so what is said here is what running says.
    private void BadForms(FileInfo file, string text, SymbolResolver resolver, ProgramNames names,
        List<TextRange> opaque, List<Finding> findings, Report add)
    {
        IReadOnlyList<SExprBase> forms;
        try
        {
            forms = SourceStore.Parse(text);
        }
        catch (ParseException)
        {
            return;
        }

        var index = new TextIndex(text);

        TextRange RangeOf(SExprBase code)
        {
            var start = index.Offset(code.Position);
            return new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
        }

        var seen = new FormsInText(FormsFor(file), () => Defining.Names(forms), () => MacroShapes.Declared(forms));
        Environment? made = null; // what the program defines, made where a form is first checked
        Environment Scope() => made ??= Evaluator.DefinedBy(names.Known);

        Dictionary<SourcePosition, List>? placed = null; // the lists of the parse above, by where they are

        // The check is made again on the list that says which text it is in, as only of that one can a fix be offered.
        bool Report(Func<List, EvalException?> check, List list, bool hides = true)
        {
            if (check(list) is not { } found || SeverityOf("bad-form", Warning) is not (> 0 and var severity)) return false;
            var error = ListsOf(forms).TryGetValue(new SourcePosition(list.Position.Line, list.Position.Column), out var same)
                ? check(same) ?? found
                : found;
            findings.Add(Diagnostics.From(text, error.Diagnostic, error.Position, error.Detail, severity, "bad-form"));
            // What is in a form of the wrong shape may not be what it looks to be, so nothing more is said of it.
            if (hides) opaque.Add(RangeOf(list));
            return true;
        }

        Dictionary<SourcePosition, List> ListsOf(IReadOnlyList<SExprBase> top)
        {
            if (placed is not null) return placed;
            placed = [];
            var pending = new Stack<SExprBase>(top);
            while (pending.TryPop(out var code))
                if (code is List { IsEmpty: false } list)
                {
                    if (list.Position.IsKnown)
                        placed.TryAdd(new SourcePosition(list.Position.Line, list.Position.Column), list);
                    foreach (var item in list) pending.Push(item);
                }

            return placed;
        }

        var silent = new List<TextRange>(); // what is in these means whatever the form around it makes of it
        var calls = resolver.Calls;
        // The resolver reads another parse, so the lists are told apart by where they are written.
        foreach (var (written, local, step, canWait) in calls.OrderBy(c => index.Offset(c.Form.Position)))
        {
            var range = RangeOf(written);
            if (silent.Any(s => s.Start < range.Start && range.End <= s.End)) continue;
            if (written.First is not Symbol { Package: null } head || local) continue;
            var name = Evaluator.Unprefixed(head.Name);
            var own = names.Known.Contains(head.Name);
            if (name is "defn" or "defun" && !own)
            {
                silent.Add(range);
                OtherDefinition(written, name);
                continue;
            }

            if (name == "defmacro" && !own && Report(list => Evaluator.DeclarationError(list, names.Known), written))
            {
                silent.Add(range);
                continue;
            }

            var macro = seen.Find(head.Name) is { FromMacro: true } shaped ? shaped : null;
            // Nothing is known of what is made of the arguments of a macro that says nothing of them, or of a name that
            // may be such a macro, from a file or a package that cannot be read.
            var unknown = macro is null && (names.Unread.Contains(head.Name)
                || !names.Complete && !own && !Evaluator.IsReserved(head.Name) && !IsNotPlain(head.Name)
                && !GlobalNames.Contains(name) && Evaluator.SpecialFormOf(name) is null);
            if (unknown || macro is null && (IsUserMacro(file, head.Name) || IsOpaque(file, head.Name)))
                silent.Add(range);

            // What is inside is as sound as it looks, so is still read.
            if (!canWait && !own && name is "await" or "<!" or ">!"
                && Report(Evaluator.AwaitOutsideAsync, written, hides: false))
                continue;

            if (step) continue;
            if (macro is not null && Report(list => Evaluator.ShapeError(macro, list, Scope()), written))
            {
                silent.Add(range);
                continue;
            }

            // Where not every name the program has can be told, only a reserved name is sure to mean the form.
            if (macro is null && !own && (names.Complete || Evaluator.IsReserved(head.Name))
                && Report(list => Evaluator.ShapeError(list, Scope(), own: false), written))
                silent.Add(range);
        }

        // (defn name [a b] body) or (defun name (a b) body), which is one mistake, so nothing inside it is reported.
        void OtherDefinition(List list, string word)
        {
            var whole = RangeOf(list);
            opaque.Add(whole);
            var use = RangeOf(list.First);
            string hint;
            var fixes = new List<DocumentFix>();
            if (list.Count >= 3 && list[1] is Symbol function && ParameterText(RangeOf(list[1]).End) is var (parameters, end))
            {
                var definition = parameters.Length == 0 ? function.Name : $"{function.Name} {parameters}";
                hint = $"Write (define ({definition}) ...).";
                fixes.Add(new DocumentFix($"Write it with define", Confidence.Likely, [(use.Start, end, $"define ({definition})")]));
            }
            else
            {
                hint = "Write (define (name parameter...) body...).";
            }

            if (SeverityOf("undefined-symbol", Warning) is > 0 and var severity)
                findings.Add(new Finding(use, severity, "undefined-symbol", $"'{word}' is not defined")
                {
                    Hint = hint, Fixes = fixes
                });
        }

        // What is between the brackets after a function's name, and where they end.
        (string Parameters, int End)? ParameterText(int from)
        {
            while (from < text.Length && char.IsWhiteSpace(text[from])) from++;
            if (from >= text.Length || text[from] is not ('[' or '(')) return null;
            var close = text[from] == '[' ? text.IndexOf(']', from) : (Parser.EndOfExpression(text, from) ?? 0) - 1;
            return close > from ? (text[(from + 1)..close].Trim(), close + 1) : null;
        }

        Requires(file, text, forms, RangeOf, add);
        NotExported(file, resolver, add);
    }

    private void Requires(FileInfo file, string text, IReadOnlyList<SExprBase> forms, Func<SExprBase, TextRange> rangeOf,
        Report add)
    {
        foreach (var form in forms)
        {
            if (form is not List { Count: > 1 } list || !Evaluator.Is(list.First, "require")) continue;
            var (target, byName) = list[1] switch
            {
                StringValue s => (s.Value, false),
                Symbol s => (s.ToSyntax(), true),
                _ => (null, false)
            };
            if (target is null) continue;

            if (byName && Libraries.IsReserved(target))
            {
                if (_workspace.BuiltIn(target) is not { } module)
                    add(rangeOf(list[1]), $"require: there is no built-in module {target}", Warning, "module",
                        advice: Advice.Near(target, Suggest.Similar(target, Libraries.Names)));
                else
                    Referred(list, module, target, rangeOf, add);
                continue;
            }

            var require = file.Requires.FirstOrDefault(r => !r.IsLoad && r.ByName == byName
                && (byName ? r.Target == ModuleNames.ToFile(target) : r.Target == target));
            if (require is null) continue;
            if (_workspace.Resolve(file, require) is { } found) Referred(list, found, found.ModuleName, rangeOf, add);
            else if (Missing(file, byName ? ModuleNames.ToFile(target) : target, byName)
                     // A package form can give any module, and nothing is restored to see.
                     && !(byName && _workspace.Files.Any(f => f.HasPackageForm)))
            {
                var restore = byName && _workspace.LibrariesOf(file.Uri) is { NotRestored: true }
                    ? "; lispish restore gets the modules of the project's packages"
                    : "";
                add(rangeOf(list[1]), byName
                    ? $"require: there is no module file {ModuleNames.ToFile(target)}{restore}"
                    : $"require: there is no file {target}", Warning, "module");
            }
        }

        foreach (var form in forms)
        {
            if (form is List { Count: 2 } load && Evaluator.Is(load.First, "load")
                && load[1] is StringValue path && Missing(file, path.Value, byName: false))
                add(rangeOf(load[1]), $"load: there is no file {path.Value}", Warning, "module");
        }
    }

    // Whether there is no such file on disk, looked for where running the program would.
    private static bool Missing(FileInfo from, string path, bool byName) =>
        Uri.TryCreate(from.Uri, UriKind.Absolute, out var uri) && uri.IsFile
        && Evaluator.FindFile(path, byName, Path.GetDirectoryName(uri.LocalPath)!) is null;

    // The names given to :refer that the module does not export. A file that is not a module exports everything it has.
    private static void Referred(List require, FileInfo module, string? name, Func<SExprBase, TextRange> rangeOf, Report add)
    {
        if (module.ModuleName is null) return;
        var items = require.ToArray();
        var at = Array.FindIndex(items, i => i is KeywordValue { Name: "refer" });
        if (at < 0 || at + 1 >= items.Length || items[at + 1] is not List referred) return;
        foreach (var symbol in referred.OfType<Symbol>())
            if (!module.ExportList.Contains(symbol.Name))
                add(rangeOf(symbol), $"{name} does not export {symbol.Name}", Warning, "module",
                    advice: Advice.Near(symbol.Name, Suggest.Similar(symbol.Name, module.ExportList)));
    }

    // alias/name, where the module that the alias stands for does not export the name.
    private void NotExported(FileInfo file, SymbolResolver resolver, Report add)
    {
        var modules = file.Requires.Where(r => r.Alias is not null)
            .GroupBy(r => r.Alias!).ToDictionary(g => g.Key, g => _workspace.Resolve(file, g.First()));
        foreach (var use in resolver.Uses.Where(u => !u.IsLocal && !u.IsDeclaration && u.Kind == UseKind.Code))
        {
            var slash = use.Name.IndexOf('/');
            if (slash <= 0 || slash == use.Name.Length - 1
                || !modules.TryGetValue(use.Name[..slash], out var module) || module?.ModuleName is null)
                continue;
            var member = use.Name[(slash + 1)..];
            var bare = member.Contains('<') ? member[..member.IndexOf('<')] : member;
            if (module.ExportList.Contains(member) || module.ExportList.Contains(bare)) continue;
            var near = Suggest.Similar(member, module.ExportList).Select(n => use.Name[..(slash + 1)] + n).ToList();
            add(use.Range, $"{module.ModuleName} does not export {member}", Warning, "module",
                advice: Advice.Near(use.Name, near));
        }
    }
}
