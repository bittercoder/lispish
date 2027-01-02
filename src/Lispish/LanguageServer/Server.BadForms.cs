namespace Lispish.LanguageServer;

// What fails every time it runs, and can be told from the text: special forms of the wrong shape, await where nothing can
// wait, a require of what is not there, and another Lisp's way of defining a function.
internal sealed partial class Server
{
    // What running a form would refuse of how it is written, for each list that stands where code does. The resolver
    // says which those are, and each form's own check says what is wrong, so what is said here is what running says.
    private void BadForms(FileInfo file, string text, SourceLists lists, SymbolResolver resolver, ProgramNames names,
        Spans skipped, Spans opaque, List<Finding> findings, Report add, Spans thrown, Spans oldForms)
    {
        IReadOnlyList<SExprBase> forms;
        try
        {
            forms = lists.Forms;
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

        // The check is made again on the list that says which text it is in, as only of that one can a fix be offered.
        bool Report(Func<List, EvalException?> check, List list, bool hides = true)
        {
            if (check(list) is not { } found) return false;
            // An interface is defined before anything runs that could catch what is wrong with it.
            var stops = found.IsOldForm || (found.IsImpossibleType || IsTopInterface(list)) && !thrown.Holds(RangeOf(list));
            if (SeverityOf("bad-form", stops ? Error : Warning) is not (> 0 and var severity)) return false;
            if (found.IsOldForm) oldForms.Add(RangeOf(list));
            var error = lists.At(index.Offset(list.Position)) is { } same ? check(same) ?? found : found;
            findings.Add(Diagnostics.From(text, error.Diagnostic, error.Position, error.Detail, severity, "bad-form"));
            // What is in a form of the wrong shape may not be what it looks to be, so nothing more is said of it. An old
            // one means what it did, so what is in it is still looked at.
            if (hides && !found.OldFormRefusal) Hide(RangeOf(list));
            return true;
        }

        bool IsTopInterface(List list) =>
            list.First is Symbol { Name: "definterface" } && forms.Any(f => index.Offset(f.Position) == index.Offset(list.Position));

        void Hide(TextRange form)
        {
            skipped.Add(form);
            opaque.Add(form);
        }

        var bindings = new HashSet<int>(); // lists of fstr and $ that start with a name they bind
        var calls = resolver.Calls;
        var unions = new Evaluator.NotedUnions();
        // A generic union of a required file is a type's name too, whatever case it starts with.
        foreach (var (name, type) in TypesOf(file, lists))
            if (TypeDefs.Of(type) is { Definition: { Kind: TypeDefKind.Sum, Parameters.Count: > 0 } })
                unions.Generic.Add(name);
        var top = forms.Select(f => index.Offset(f.Position)).ToHashSet();
        // The resolver reads another parse, so the lists are told apart by where they are written.
        foreach (var (written, local, step, canWait) in calls.OrderBy(c => index.Offset(c.Form.Position)))
        {
            var range = RangeOf(written);
            if (skipped.HoldsInside(range) || bindings.Contains(range.Start)) continue;
            if (written.First is not Symbol { Package: null } head || local) continue;
            var name = Evaluator.Unprefixed(head.Name);
            var own = names.Known.Contains(head.Name);
            if (RunsItsArguments(file, head.Name))
                bindings.UnionWith(Bindings(written, head.Name).Select(b => index.Offset(b.Position)));
            if (name is "defun" && !own)
            {
                OtherDefinition(written, name);
                continue;
            }

            if (name == "defmacro" && !own && Report(list => Evaluator.DeclarationError(list, names.Known), written))
                continue;

            var macro = seen.Find(head.Name) is { FromMacro: true } shaped ? shaped : null;
            // What is inside is as sound as it looks, so is still read.
            if (!canWait && !own && name is "await" or "<!" or ">!"
                && Report(Evaluator.AwaitOutsideAsync, written, hides: false))
                continue;

            if (step) continue;
            if (macro is not null && Report(list => Evaluator.ShapeError(macro, list, Scope()), written))
                continue;

            // Where not every name the program has can be told, only a reserved name is sure to mean the form.
            unions.AtTop = top.Contains(range.Start);
            // A record replaces a case of its name.
            if (unions.AtTop && name is "defrecord" && written.Count > 1 && written[1] is Symbol record)
                unions.Cases.Remove(record.Name);
            if (macro is null && !own
                && (names.Complete || Evaluator.IsReserved(head.Name) || OldForms.IsOldHead(head.Name)))
                Report(list => Evaluator.ShapeError(list, Scope(), own: false, unions), written);
        }

        // (defun name (a b) body), which is one mistake, so nothing inside it is reported.
        void OtherDefinition(List list, string word)
        {
            var whole = RangeOf(list);
            Hide(whole);
            var use = RangeOf(list.First);
            string hint;
            var fixes = new List<DocumentFix>();
            if (list.Count >= 3 && list[1] is Symbol function && ParameterText(RangeOf(list[1]).End) is var (parameters, end))
            {
                var definition = $"defn {function.Name} [{parameters}]";
                hint = $"Write ({definition} ...).";
                fixes.Add(new DocumentFix("Write it with defn", Confidence.Likely, [(use.Start, end, definition)]));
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

        Requires(file, text, forms, RangeOf, add);
        NotExported(file, resolver, add);
        ByModuleName(file, text, resolver, add);
    }

    // The lists of (:each (name coll) ...) in fstr, and those before the template of $ that are not a culture.
    private static IEnumerable<List> Bindings(List call, string word)
    {
        var items = call.ToArray();
        if (word == "$")
            return items.Skip(1).Where((item, i) => item is List && items[i] is not KeywordValue { Name: "culture" })
                .Cast<List>();

        return items.OfType<List>().SelectMany(Each);

        static IEnumerable<List> Each(List part)
        {
            var inner = part.ToArray();
            if (inner is [KeywordValue { Name: "each" }, List binding, ..]) yield return binding;
            foreach (var found in inner.OfType<List>().SelectMany(Each)) yield return found;
        }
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
                if (Workspace.BuiltIn(target) is not { } module)
                    add(rangeOf(list[1]), $"require: there is no built-in module {target}", Warning, "module",
                        advice: Advice.Near(target, Suggest.Similar(target, Libraries.Names)));
                else
                    Referred(list, module, target, rangeOf, add);
                continue;
            }

            var require = file.Requires.FirstOrDefault(r => !r.IsLoad && r.ByName == byName
                && (byName ? r.Target == ModuleNames.ToFile(target) : r.Target == target));
            if (require is null) continue;
            if (_workspace.Resolve(file, require) is { } found)
            {
                Referred(list, found, found.ModuleName, rangeOf, add);
                Unreadable("require", target, found, rangeOf(list[1]), add);
            }
            else if (Missing(file, byName ? ModuleNames.ToFile(target) : target, byName)
                     // A package form can give any module, and nothing is restored to see.
                     && !(byName && _workspace.Files.Any(f => f.HasPackageForm)))
            {
                var advice = byName ? _workspace.LibrariesOf(file.Uri)?.HowToGetModules : null;
                add(rangeOf(list[1]), byName
                    ? $"require: there is no module file {ModuleNames.ToFile(target)}{advice}"
                    : $"require: there is no file {target}", Warning, "module");
            }
        }

        foreach (var form in forms)
        {
            if (form is not List { Count: 2 } load || !Evaluator.Is(load.First, "load") || load[1] is not StringValue path)
                continue;
            if (Missing(file, path.Value, byName: false))
                add(rangeOf(load[1]), $"load: there is no file {path.Value}", Warning, "module");
            else if (_workspace.Resolve(file, new RequireInfo(path.Value, false, null, [], IsLoad: true)) is { } loaded)
                Unreadable("load", path.Value, loaded, rangeOf(load[1]), add);
        }
    }

    // A file that does not parse, which stops the program that asks for it before it starts.
    private static void Unreadable(string form, string target, FileInfo found, TextRange at, Report add)
    {
        if (Diagnostics.FirstError(found.Text) is not { } wrong) return;
        var line = new TextIndex(found.Text).PositionOf(wrong.Range.Start).Line + 1;
        add(at, $"{form}: {target} does not parse: {wrong.Message} on line {line}", Warning, "module");
    }

    // Whether there is no such file on disk, looked for where running the program would.
    private static bool Missing(FileInfo from, string path, bool byName) =>
        Uri.TryCreate(from.Uri, UriKind.Absolute, out var uri) && uri.IsFile
        && Evaluator.FindFile(path, byName, Path.GetDirectoryName(uri.LocalPath)!) is null;

    // The names given to :refer that the module does not export. A file that is not a module exports everything it has.
    private static void Referred(List require, FileInfo module, string? name, Func<SExprBase, TextRange> rangeOf, Report add)
    {
        if (module.ModuleName is null) return;
        Hiding(require, rangeOf, add);
        var items = require.ToArray();
        var at = Array.FindIndex(items, i => i is KeywordValue { Name: "refer" });
        if (at < 0 || at + 1 >= items.Length || items[at + 1] is not List referred) return;
        foreach (var symbol in referred.OfType<Symbol>())
            if (!module.ExportList.Contains(symbol.Name))
                add(rangeOf(symbol), $"{name} does not export {symbol.Name}", Warning, "module",
                    advice: Advice.Near(symbol.Name, Suggest.Similar(symbol.Name, module.ExportList)));
    }

    // A referred name is written bare, so one that is a form's hides the form in the file that refers it.
    private static void Hiding(List require, Func<SExprBase, TextRange> rangeOf, Report add)
    {
        var items = require.ToArray();
        SExprBase[] After(string option)
        {
            var at = Array.FindIndex(items, i => i is KeywordValue keyword && keyword.Name == option);
            return at >= 0 && at + 1 < items.Length && items[at + 1] is List list ? [.. list] : [];
        }

        // As a require does, the last of two renames of one name counts.
        var renamed = new Dictionary<string, Symbol>(StringComparer.Ordinal);
        foreach (var pair in After("rename").OfType<List>())
            if (pair is { Count: 2 } && pair[0] is Symbol from && pair[1] is Symbol to)
                renamed[from.Name] = to;
        foreach (var referred in After("refer").OfType<Symbol>())
        {
            var local = renamed.GetValueOrDefault(referred.Name, referred);
            if (Evaluator.CoreForms.Find(local.Name) is { Form.Reserved: false })
                add(rangeOf(local), $"'{local.Name}' hides the built-in form '{local.Name}' here; lisp/{local.Name} is still the built-in one",
                    Warning, "shadowed-form");
        }
    }

    // module/name, where only a type or a test of the module can be written with the module's own name.
    private void ByModuleName(FileInfo file, string text, SymbolResolver resolver, Report add)
    {
        var modules = new Dictionary<string, (FileInfo Module, List<RequireInfo> Requires)>(StringComparer.Ordinal);
        foreach (var require in file.Requires)
            if (_workspace.Resolve(file, require) is { } target
                && CrossFile.QualifierOf(file, require, target) is { } qualifier)
            {
                if (!modules.TryGetValue(qualifier, out var known)) modules[qualifier] = known = (target, []);
                known.Requires.Add(require);
            }

        if (modules.Count == 0) return;
        var values = new Lazy<HashSet<int>>(() => ValuePositions(file, text, resolver));
        foreach (var use in resolver.Uses.Where(u => !u.IsLocal && !u.IsDeclaration && u.Kind == UseKind.Code))
        {
            var slash = use.Name.IndexOf('/');
            if (slash <= 0 || slash == use.Name.Length - 1 || !modules.TryGetValue(use.Name[..slash], out var found)
                || resolver.IsPatternHead(use.Range.Start) || resolver.IsTypeOperand(use.Range.Start) || file.Named(use.Name).Any()
                || Session?.TryLookup(use.Name, out _) == true)
                continue;
            var (module, requires) = found;
            var member = use.Name[(slash + 1)..];
            var bare = member.Split('<')[0];
            // A member of a type, as in module/Color.Red.
            if (bare.Contains('.')) continue;
            if (!module.ExportList.Contains(bare))
            {
                ReportNotExported(module, use, slash, add);
                continue;
            }

            var called = text.AsSpan(0, use.Range.Start).TrimEnd().EndsWith("(");
            var asValue = !called && values.Value.Contains(use.Range.Start);
            if (asValue && _crossFile.IsExportOf(module, bare, CrossFile.IsTypeOnly))
            {
                AddTypeAsValue(use.Range, use.Name, add);
                continue;
            }

            // A record's name is its constructor, which only an alias or a :refer gives.
            if (!(asValue && _crossFile.IsExportOf(module, bare, static d => d.SymbolKind == Definitions.Struct))
                && _crossFile.IsWrittenByModuleName(module, bare, called))
                continue;
            add(use.Range, $"'{use.Name}' is not defined", Warning, "undefined-symbol",
                advice: new Advice(HowToReach(module.ModuleName!, bare, requires), static (_, _) => []));
        }
    }

    private static string HowToReach(string module, string name, List<RequireInfo> requires)
    {
        if (requires.FirstOrDefault(r => r.Alias is not null) is { Alias: var alias }) return $"Write {alias}/{name}.";
        if (requires.SelectMany(r => r.Refer).FirstOrDefault(r => r.Name == name) is { Local: { } local })
            return $"Write {local}, which the require brings in.";
        var target = requires[0].ByName ? module : $"\"{requires[0].Target}\"";
        return $"The module {module} exports {name}: (require {target} :as {module})";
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
            ReportNotExported(module, use, slash, add);
        }
    }

    private static void ReportNotExported(FileInfo module, SymbolResolver.Use use, int slash, Report add)
    {
        var member = use.Name[(slash + 1)..];
        var near = Suggest.Similar(member, module.ExportList).Select(n => use.Name[..(slash + 1)] + n).ToList();
        add(use.Range, $"{module.ModuleName} does not export {member}", Warning, "module",
            advice: Advice.Near(use.Name, near));
    }
}
