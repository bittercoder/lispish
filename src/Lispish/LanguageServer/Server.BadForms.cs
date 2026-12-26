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
        "quasiquote", "lambda", "async-lambda", "fn", "fn-async", "defn", "defn-async"
    ];

    // Forms whose insides are data, or are not run as they are written.
    private static readonly HashSet<string> NotRun =
    [
        "quote", "quasiquote", "defmacro", "defrecord", "defunion", "definterface", "defprotocol", "defexception",
        "import", "module", "require", "reflect"
    ];

    // The ranges of the lists that start with one of some words. A lambda's parameters are not a call, though its body has
    // calls, so only the parameter list is given for it.
    private static IEnumerable<TextRange> Forms(string text, List<Node> nodes, Func<string, bool> wanted)
    {
        foreach (var node in nodes.Where(n => n.Kind == NodeKind.List))
        {
            if (node.Children is [{ Kind: NodeKind.Atom } head, ..] && Word(text, head) is var word && wanted(word))
            {
                if (word is "lambda" or "async-lambda" or "fn" or "fn-async")
                {
                    if (node.Children.Count > 1) yield return new TextRange(node.Children[1].Start, node.Children[1].End);
                }
                else if (word is "defn" or "defn-async")
                {
                    // Only the parameters are no call.
                    if (TextDefinition.Of(text, node) is { Parameters: var parameters })
                        yield return new TextRange(parameters.Start, parameters.End);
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

    private void BadForms(string uri, FileInfo file, string text, SymbolResolver resolver, List<TextRange> opaque,
        List<Finding> findings, Report add)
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

        var required = file.Requires.SelectMany(r => r.Refer.Select(x => x.Local)).ToHashSet();
        // What a require brings in by name is the program's own, as what it defines is.
        var defined = file.Definitions.Select(d => d.Name).Concat(required).ToHashSet();
        var index = new TextIndex(text);

        TextRange RangeOf(SExprBase code)
        {
            var start = index.Offset(code.Position);
            return new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
        }

        var seen = new FormsInText(FormsFor(file), () => Defining.Names(forms), () => MacroShapes.Declared(forms));

        void Report(EvalException? error, List list)
        {
            if (error is null || SeverityOf("bad-form", Warning) is not (> 0 and var severity)) return;
            findings.Add(Diagnostics.From(text, error.Diagnostic, error.Position, error.Detail, severity, "bad-form"));
            opaque.Add(RangeOf(list));
        }

        Environment? scope = null; // what the program defines, made where a macro's call is first checked

        // The parts of a shaped macro's call that are code, which is all of it that can be judged.
        void Parts(IEnumerable<SExprBase> items, PartMatcher matcher, bool cannotWait)
        {
            foreach (var item in items)
            {
                var part = matcher.Next(item);
                if (part.Parts is not null && (part.IsBindingList ? BindingList.Of(item) : item as List) is { } group)
                {
                    var (inner, from) = PartMatcher.ForGroup(part);
                    Parts(group.Skip(from), inner, cannotWait);
                }
                else if (part.Role is PartRole.Code or PartRole.Value) Walk(item, cannotWait);
            }
        }

        void Walk(SExprBase code, bool cannotWait, bool step = false)
        {
            // A literal's items are evaluated as arguments are.
            var items = code switch
            {
                VectorValue vector => vector.Items,
                SetValue set => [.. set.Items],
                MapValue map => [.. map.Items.SelectMany(entry => new[] { entry.Key, entry.Value })],
                _ => (IEnumerable<SExprBase>?)null
            };
            if (items is not null)
            {
                foreach (var item in items) Walk(item, cannotWait);
                return;
            }

            if (code is not List { IsEmpty: false } list || !list.Position.IsKnown
                || resolver.HasData && resolver.IsData(index.Offset(list.Position)))
                return;
            var written = list.First is Symbol { Package: null } head ? head.Name : null;
            var name = written is null ? null : Evaluator.Unprefixed(written);
            if (name is not null)
            {
                if (name == "defun" && !defined.Contains(name))
                {
                    OtherDefinition(list, name);
                    return;
                }

                if (name == "defmacro" && !defined.Contains(name))
                {
                    Report(Evaluator.DeclarationError(list, defined), list);
                    return;
                }

                // Unless a local has taken the name.
                if (!step && seen.Find(written!) is { FromMacro: true } macro
                    && !(resolver.Resolve(index.Offset(((Symbol)list.First).Position)) is { IsLocal: true }))
                {
                    if (Evaluator.ShapeError(macro, list, scope ??= Evaluator.DefinedBy(defined)) is { } wrong)
                    {
                        Report(wrong, list);
                        return;
                    }

                    // One of the program's own may quote its data, so only what its shape says is code is looked at.
                    if (IsUserMacro(file, written!))
                    {
                        // The macro may put an argument into code that can wait, as go does, so that is not said here.
                        Parts(list.Rest, PartMatcher.ForForm(macro.Parts), cannotWait: false);
                        return;
                    }
                }

                if (NotRun.Contains(name) || IsUserMacro(file, written!)) return;
                if (name == "await" && cannotWait)
                    add(RangeOf(list),
                        "await can only be used in the body of defn-async or fn-async, not in a function written inside it",
                        Warning, "bad-form");

                if (!defined.Contains(written!) && Evaluator.ShapeError(list, defined) is { } error)
                {
                    Report(error, list);
                    return;
                }
            }

            // A call of the program's own function by the name of a form is a call like any other.
            var own = written is not null && !Evaluator.IsReserved(written) && defined.Contains(written);
            var inside = (own ? null : name) switch
            {
                "lambda" or "fn" or "defn" or "lazy-seq" => true,
                "define" when list.Count >= 2 && list[1] is List => true,
                "define-async" or "defn-async" or "async-lambda" or "fn-async" or "go" or "go-loop" => false,
                _ => cannotWait
            };
            // The steps of a threading macro are written without what is threaded into them, so their shapes are not
            // checked. In one that is itself a step, what is written first is a step too.
            var steps = own || name is not ("->" or "->>" or "doto") ? int.MaxValue : step ? 1 : 2;
            var at = 0;
            foreach (var item in list) Walk(item, inside, at++ >= steps);
        }

        // (defun name (a b) body), which is one mistake, so nothing inside it is reported.
        void OtherDefinition(List list, string word)
        {
            var whole = RangeOf(list);
            opaque.Add(whole);
            var use = RangeOf(list.First);
            string hint;
            var fixes = new List<DocumentFix>();
            if (list.Count >= 3 && list[1] is Symbol function && ParameterText(RangeOf(list[1]).End) is var (parameters, end))
            {
                var written = $"defn {function.Name} [{parameters}]";
                hint = $"Write ({written} ...).";
                fixes.Add(new DocumentFix("Write it with defn", Confidence.Likely, [(use.Start, end, written)]));
            }
            else
            {
                hint = "Write (defn name [parameter...] body...).";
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

        foreach (var form in forms) Walk(form, false);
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
