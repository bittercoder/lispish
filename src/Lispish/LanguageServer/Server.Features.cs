using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>The requests about what is in a document.</summary>
internal sealed partial class Server
{
    private void RegisterFeatures()
    {
        _requests["textDocument/documentSymbol"] = parameters => WithFlowSymbols(
            TextOf(parameters), FormsFor(UriOf(parameters)));
        _requests["textDocument/definition"] = Definition;
        _requests["textDocument/typeDefinition"] = TypeDefinition;
        _requests["textDocument/references"] = References;
        _requests["textDocument/documentHighlight"] = DocumentHighlight;
        _requests["textDocument/prepareRename"] = PrepareRename;
        _requests["textDocument/rename"] = Rename;
        _requests["textDocument/hover"] = Hover;
        _requests["textDocument/completion"] = Completion;
        _requests["completionItem/resolve"] = ResolveCompletionItem;
        _requests["textDocument/signatureHelp"] = SignatureHelp;
        _requests["textDocument/inlayHint"] = InlayHints;
        _requests["textDocument/rangeFormatting"] = parameters =>
        {
            var text = TextOf(parameters);
            var index = new TextIndex(text);
            var range = parameters!["range"]!;
            return Formatting.RangeEdits(text,
                index.Offset((int)range["start"]!["line"]!, (int)range["start"]!["character"]!),
                index.Offset((int)range["end"]!["line"]!, (int)range["end"]!["character"]!),
                FormsFor(UriOf(parameters)));
        };
        _requests["textDocument/onTypeFormatting"] = parameters =>
        {
            var text = TextOf(parameters);
            var offset = CursorOffset(new TextIndex(text), parameters);
            var forms = FormsFor(UriOf(parameters));
            return (string?)parameters["ch"] switch
            {
                "\n" => Formatting.IndentEdits(text, offset, forms),
                // Closing the outermost bracket of a top-level form formats that form.
                [var closer] when BracketPairs.IsCloser(closer) => Formatting.ClosingEdits(text, offset, forms),
                _ => []
            };
        };
        _requests["textDocument/codeAction"] = parameters =>
        {
            var text = TextOf(parameters);
            var index = new TextIndex(text);
            var range = parameters!["range"]!;
            var uri = UriOf(parameters);
            var start = index.Offset((int)range["start"]!["line"]!, (int)range["start"]!["character"]!);
            var end = index.Offset((int)range["end"]!["line"]!, (int)range["end"]!["character"]!);
            var findings = FindingsOf(uri, text);
            return CodeActions.For(uri, text, start, end, findings, FormsFor(uri),
                // Lazy, so that nothing is worked out for a document that has no actions.
                DeclareParameterTypes(uri, text, start, end)
                    .Concat(WriteMatch(uri, text, start, end))
                    .Concat(WriteFunction(uri, text, start, end, findings)));
        };
        _requests["textDocument/semanticTokens/full"] = parameters => SemanticTokens(parameters, range: false);
        _requests["textDocument/semanticTokens/range"] = parameters => SemanticTokens(parameters, range: true);
        _requests["textDocument/foldingRange"] = FoldingRanges;
        _requests["textDocument/selectionRange"] = SelectionRanges;
        _requests["textDocument/formatting"] = parameters => Formatting.Edits(
            TextOf(parameters), FormsFor(UriOf(parameters)));
    }

    private JsonNode? Definition(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var position = parameters!["position"]!;
        var offset = index.Offset((int)position["line"]!, (int)position["character"]!);
        if (FlowDefinition(text, offset) is { } flowNode) return new JsonObject { ["uri"] = UriOf(parameters), ["range"] = index.Range(flowNode.IdStart, flowNode.IdEnd) };
        if (index.TokenAt(offset) is not var (start, end)) return null;
        var name = text[start..end];
        // A local name goes to its binding, which a global of the same name does not hide from the walk.
        var (from, to) = EditingResolverOf(UriOf(parameters), text)?.Resolve(offset) is { Declaration: { } declaration }
            ? (declaration.Range.Start, declaration.Range.End)
            : Definitions.Find(text, KnownForms).FirstOrDefault(d => d.Name == name && d.SymbolKind != 6) is { } definition
                ? (definition.NameStart, definition.NameEnd)
                : (-1, -1);
        var uri = UriOf(parameters);
        if (from < 0)
            return (OriginAt(uri, offset) ?? SharedProtocolFunction(uri, name)) is { File.IsBuiltIn: false } origin && PlaceOf(origin) is var (first, last)
                ? new JsonObject { ["uri"] = DisplayUri(origin.File.Uri), ["range"] = new TextIndex(origin.File.Text).Range(first, last) }
                : null;
        return new JsonObject { ["uri"] = uri, ["range"] = index.Range(from, to) };
    }

    // A protocol's function that a file with no module shares with the files that it is loaded or required with.
    private Origin? SharedProtocolFunction(string uri, string name) =>
        _workspace.Find(uri) is { } file
        && SharingLoaders(file).Prepend(file)
            .SelectMany(from => Reached(from, Shared).Prepend(from))
            .FirstOrDefault(f => ProtocolText.All(f.Text, Syntax.Of(f.Text)).ContainsKey(name)) is { } declaring
            ? new Origin(declaring, name)
            : null;

    // The files with no module whose definitions a file's loads and plain requires make global.
    private IEnumerable<FileInfo> Shared(FileInfo file) =>
        file.Requires.Where(r => r.IsLoad || r.Alias is null && r.Refer.Count == 0)
            .Select(r => _workspace.Resolve(file, r)).OfType<FileInfo>().Where(f => f.ModuleName is null);

    // Where an origin's name is written. A protocol's function is no definition of its own.
    private static (int Start, int End)? PlaceOf(Origin origin) =>
        origin.File.Named(origin.Name).FirstOrDefault(d => d.SymbolKind != 6) is { } definition
            ? (definition.NameStart, definition.NameEnd)
            : ProtocolText.All(origin.File.Text, Syntax.Of(origin.File.Text)).GetValueOrDefault(origin.Name) is { } written
                ? (written.Signature.Children[0].Start, written.Signature.Children[0].End)
                : null;

    // What the name under the cursor means, with the text index to turn its places into ranges.
    private (Resolution Resolution, TextIndex Index)? ResolveAt(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        return ResolverOf(UriOf(parameters), text)?.Resolve(CursorOffset(index, parameters)) is { } resolution
            ? (resolution, index)
            : null;
    }

    private JsonNode? References(JsonNode? parameters)
    {
        var result = new JsonArray();
        if (ResolveAt(parameters) is not var (resolution, index)) return result;
        var uri = UriOf(parameters);
        var includeDeclaration = (bool?)parameters["context"]?["includeDeclaration"] ?? true;
        if (!resolution.IsLocal && NameOriginAt(uri, CursorOffset(index, parameters)) is { } origin)
        {
            foreach (var site in _crossFile.Sites(origin).Where(s => includeDeclaration || !s.IsDeclaration))
                result.Add(new JsonObject
                {
                    ["uri"] = DisplayUri(site.File.Uri),
                    ["range"] = new TextIndex(site.File.Text).Range(site.Range.Start, site.Range.End)
                });
            return result;
        }

        foreach (var occurrence in resolution.Occurrences.Where(o => includeDeclaration || !o.IsDeclaration))
            result.Add(new JsonObject { ["uri"] = uri, ["range"] = index.Range(occurrence.Range.Start, occurrence.Range.End) });
        return result;
    }

    private JsonNode? DocumentHighlight(JsonNode? parameters)
    {
        var result = new JsonArray();
        if (ResolveAt(parameters) is not var (resolution, index)) return result;
        foreach (var occurrence in resolution.Occurrences)
            result.Add(new JsonObject
            {
                ["range"] = index.Range(occurrence.Range.Start, occurrence.Range.End),
                ["kind"] = occurrence.IsDeclaration ? 3 : 2 // write, read
            });
        return result;
    }

    // The language's own names are known to an evaluator, which is made when first needed as it takes a moment.
    private Evaluator? _evaluator;
    private Func<Evaluator>? _make;

    /// <summary>What makes the evaluator that is asked what names and forms there are, which a host may add to.</summary>
    internal Func<Evaluator> Make
    {
        init => _make = value;
    }
    private Evaluator Evaluator => _evaluator ??= _make?.Invoke() ?? new Evaluator();

    // Only a host adds forms, so without one the language's are all there are, and no evaluator need be made for them.
    private FormRegistry KnownForms => _make is null ? Evaluator.CoreForms : Evaluator.Forms;

    // The same, with the shapes of the macros that a file is given by what it requires.
    private FormRegistry FormsFor(string uri) => FormsFor(_workspace.Find(uri));

    private FormRegistry FormsFor(FileInfo? file)
    {
        if (file is null || file.Requires.Count == 0) return KnownForms;
        if (_formsFor.TryGetValue(file, out var made)) return made;
        var found = new Dictionary<string, Lispish.Evaluator.SpecialForm?>(StringComparer.Ordinal);
        // What a require brings in under a name, or null for a name that no require gives.
        Origin? Required(string name) =>
            _crossFile.OriginOf(file, name) is { } origin && origin.File.Uri != file.Uri ? origin : null;
        return _formsFor[file] = KnownForms.WithMacros(name =>
        {
            if (!found.TryGetValue(name, out var shape))
                found[name] = shape = Required(name) is { } origin
                    ? MacroShapes.In(origin.File.Text).GetValueOrDefault(origin.Name)
                    : null;
            return shape;
        }, name => Required(name) is not null);
    }

    // What FormsFor has made for the message being handled. Another message may have changed what a file requires.
    private readonly Dictionary<FileInfo, FormRegistry> _formsFor = new(ReferenceEqualityComparer.Instance);

    private JsonNode? Hover(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        if (FlowHover(text, index, CursorOffset(index, parameters)) is { } flowHover) return flowHover;
        if (index.TokenAt(CursorOffset(index, parameters)) is not var (start, end)) return null;
        var name = text[start..end];
        var uri = UriOf(parameters);
        var cursor = CursorOffset(index, parameters);
        // An alias may be only the start of what is written, as in Alias:Member.
        if (EditingResolverOf(uri, text)?.Resolve(cursor) is { IsLocal: false } resolution
            && resolution.Occurrences.FirstOrDefault(o => o.Range.Start <= cursor && cursor <= o.Range.End) is { } at
            && AliasNamed(uri, text, resolution.Name) is not null)
            (start, end, name) = (at.Range.Start, at.Range.End, resolution.Name);

        // Where an alias starts what is written, its origin is not that of the member after it.
        var starts = EditingResolverOf(uri, text)?.Resolve(start);
        var origin = starts is not null && starts.Name != name && AliasNamed(uri, text, starts.Name) is not null
            ? null
            : OriginAt(uri, start);
        // What was worked out of a name that declares no type.
        var typed = EditingResolverOf(uri, text)?.Resolve(cursor) is { Declaration: { } declared }
                    && WorkedOut(uri, text).TryGetValue(declared.Range.Start, out var known)
            ? $"Type: {Unify.Show(known)}"
            : null;
        // A word of a type, or a value from a set, is described by where it is written.
        var help = CompleterFor(uri).TypedHelp(name, text, end);
        if (help is not null)
            return new JsonObject
            {
                ["contents"] = new JsonObject
                {
                    ["kind"] = "markdown",
                    ["value"] = (help.Signature is { } written ? $"```lispish\n{written}\n```\n" : "") + $"{help.Kind}\n\n{help.Doc}"
                },
                ["range"] = index.Range(start, end)
            };

        // A parameter or other local is described by the line that binds it, whatever else has its name.
        var markdown = LocalMarkdown(uri, text, cursor) ?? (Evaluator.IsRemovedName(name)
            && Definitions.Find(text, KnownForms).All(d => d.Name != name)
                ? null
                : Describe(uri, text, origin, name, FormsFor(uri), local: starts is { IsLocal: true })?.Markdown);
        if (typed is not null) markdown = markdown is null ? typed : $"{markdown}\n\n{typed}";
        if (markdown is null) return null;

        return new JsonObject
        {
            ["contents"] = new JsonObject { ["kind"] = "markdown", ["value"] = markdown },
            ["range"] = index.Range(start, end)
        };
    }

    private string? LocalMarkdown(string uri, string text, int cursor)
    {
        if (EditingResolverOf(uri, text)?.Resolve(cursor) is not { IsLocal: true, Declaration: { } declaration }) return null;
        var start = declaration.Range.Start;
        // A function defined inside a form is described as any definition is.
        if (CompleterFor(uri).BindingOf(text, start) is not { } bound || bound == CompletionScope.DefinedAround) return null;
        var from = text.LastIndexOf('\n', start) + 1;
        var to = text.IndexOf('\n', start);
        return $"```lispish\n{text[from..(to < 0 ? text.Length : to)].Trim()}\n```\nlocal\n\nA {bound}.";
    }

    // What a name means, as a one-line detail and markdown: a definition in the text, one imported from the workspace, or a built-in.
    private (string Detail, string Markdown)? Describe(
        string uri, string text, Origin? origin, string name, FormRegistry? forms = null, bool local = false)
    {
        // A macro that declares its shape is written as that says, whatever its parameters are.
        var shaped = FormsInText.Of(text, forms ?? KnownForms).Find(name) is { FromMacro: true } macro
            ? MacroShape.Named(macro, name).Signature
            : null;
        if (Definitions.Find(text, KnownForms).FirstOrDefault(d => d.Name == name && d.SymbolKind != 6) is { } definition)
        {
            var signature = shaped ?? definition.Signature(text);
            var note = SignatureHelper.DefinedIn(text, Syntax.Of(text), name)
                ?.WorkedBy(() => ResultWorked(uri, text, name)).TypeNote();
            return (signature, $"```lispish\n{signature}\n```\n{definition.WrittenForm}" + (note is null ? "" : $"\n\n{note}"));
        }

        if (origin is not null && origin.File.Named(origin.Name).FirstOrDefault(d => d.SymbolKind != 6) is { } imported)
        {
            if (origin.File.IsBuiltIn) return DescribeBuiltIn(origin.File, imported, name);

            var signature = shaped ?? imported.Signature(origin.File.Text);
            var note = ImportedSignature(origin, imported)?.TypeNote(sayUnknown: false);
            return (signature, $"```lispish\n{signature}\n```\n{imported.WrittenForm} from {origin.File.ModuleName ?? Path.GetFileName(origin.File.Uri)}"
                + (note is null ? "" : $"\n\n{note}"));
        }

        // A protocol's functions are no definitions of the file's own, so they are looked for in its text.
        var declaring = origin?.File.Text ?? text;
        if (!local && ProtocolText.Find(declaring, Syntax.Of(declaring), origin?.Name ?? name) is { } declared)
            return (declared.Signature.ToString(), declared.Markdown);

        if (Evaluator.Describe(name) is var (kind, builtIn))
        {
            var signature = builtIn ?? Evaluator.FormOf(name)?.Signature ?? name;
            var doc = Evaluator.DocOf(name);
            var types = Evaluator.TypeNoteOf(name);
            return (signature, $"```lispish\n{signature}\n```\n{kind}" + (doc is null ? "" : $"\n\n{doc}") + (types is null ? "" : $"\n\n{types}"));
        }
        return null;
    }

    // A name of a built-in module, whose text the reader cannot see, so it is told as the language's own names are.
    internal static (string Detail, string Markdown)? DescribeBuiltIn(FileInfo module, Definition definition, string name)
    {
        if (SourceReading.ReadSlice(new SourceText(null, module.Text), definition.Start, definition.End) is not [List { Count: > 2 } form]) return null;
        var macro = definition.Form == "defmacro";
        var doc = TextDefinition.Doc(form);
        var signature = TextDefinition.Signature(form, definition.Form, name);
        var types = RequiredLibraries.Typed(module.ModuleName!, definition, CallSignature.ReadAll(signature)[0]).TypeNote(sayUnknown: false);
        return (signature, $"```lispish\n{signature}\n```\n{(macro ? "macro" : "function")} from {module.ModuleName}"
            + (doc is null ? "" : $"\n\n{doc}") + (types is null ? "" : $"\n\n{types}"));
    }

    private JsonNode? ResolveCompletionItem(JsonNode? item)
    {
        var resolved = item!.DeepClone();
        var data = item["data"];
        if (data?["uri"] is not { } uri || data["name"] is not { } name || !_documents.TryGetValue((string)uri!, out var text))
            return resolved;
        if (item["detail"] is not null) return resolved;
        var label = (string)name!;
        var origin = _workspace.Find((string)uri!) is { } file ? _crossFile.OriginOf(file, label) : null;
        if (Describe((string)uri!, text, origin, label) is var (detail, markdown))
        {
            resolved["detail"] = detail;
            resolved["documentation"] = new JsonObject { ["kind"] = "markdown", ["value"] = markdown };
        }

        return resolved;
    }

    private Completer CompleterFor(string uri) => new(Evaluator)
    {
        Imported = ImportedAliases(uri), Forms = FormsFor(uri), Elsewhere = (name, at) => ImportedFunction(uri, name, at),
        Worked = (text, name) => ResultWorked(uri, text, name),
        RequiredConstraints = () => RequiredConstraints(uri)
    };

    private JsonNode? Completion(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var cursor = CursorOffset(index, parameters);
        var items = new JsonArray();
        var uri = UriOf(parameters);
        var loose = false;
        var completions = CompleterFor(uri).Complete(text, cursor);
        if (completions.Items.Count == 0 && ClassStatics(uri, text, index, cursor) is { } statics)
            completions = statics;
        var start = completions.Items.Count > 0 ? completions.Start : index.NameStart(cursor);
        if (start is { } from && (from < cursor || completions.Items.Count > 0))
        {
            var typed = text[from..cursor];
            var range = index.Range(from, cursor);
            // The names of the text and of what it imports are for a name, not for what follows a colon or a slash.
            var plain = completions.Items.Count == 0 || completions.Start == index.NameStart(cursor) && typed.Length > 0 && !completions.Exclusive;
            var own = !plain ? [] : _definedNames.GetValueOrDefault(uri, [])
                .Where(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase) && n != typed);
            var said = completions.Items.Select((item, i) => (item, kind: completions.Kind(i), detail: completions.Detail(i)))
                .ToDictionary(p => p.item, p => (p.kind, p.detail));
            var order = 0;
            foreach (var name in completions.Items.Concat(own).Concat(!plain ? [] : ImportedNames(uri, typed)).Distinct())
            {
                var item = new JsonObject
                {
                    ["label"] = name,
                    ["sortText"] = $"{order++:D5}", // the order the completer ranked them in
                    ["kind"] = ItemKind(said.GetValueOrDefault(name).kind),
                    ["data"] = new JsonObject { ["uri"] = uri, ["name"] = name },
                    ["textEdit"] = new JsonObject { ["range"] = range.DeepClone(), ["newText"] = name }
                };
                // What a key or member is comes from the type it was read from, which resolving its name would not find.
                if (said.GetValueOrDefault(name) is ("keyword" or "member", { } detail))
                    item["detail"] = detail;
                // Enum values match however they are spelled, which the editor's filter does not know, so filterText is
                // what was typed and the list is incomplete.
                if ((typed is [':', ..] || name is ['(', ..]) && typed.Length > 0
                    && !name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                {
                    item["filterText"] = typed;
                    loose = true;
                }

                items.Add(item);
            }
        }

        AddFlowCompletions(items, text, index, cursor);
        return new JsonObject { ["isIncomplete"] = loose, ["items"] = items };
    }

    // The static members of a class that another file of the workspace defines, for a name such as Class:Mem being typed.
    private Completions? ClassStatics(string uri, string text, TextIndex index, int cursor)
    {
        if (index.NameStart(cursor) is not { } from || _workspace.Find(uri) is not { } file) return null;
        var token = text[from..cursor];
        var colon = token.IndexOf(':');
        if (colon <= 0 || token.IndexOf(':', colon + 1) >= 0) return null;
        var syntaxOf = new Dictionary<string, Syntax>();
        if (ClassForm(file, token[..colon], syntaxOf) is not { } owner) return null;
        var typed = token[(colon + 1)..];
        string[] names =
        [
            .. ClassMembers(owner.Text, owner.Form, "static").Where(s => s.Children.Count > 1).Select(s => Word(owner.Text, s.Children[1]))
                .Where(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).Distinct().Order(StringComparer.Ordinal)
        ];
        return names.Length == 0 ? null : new Completions(from + colon + 1, names, null, [.. names.Select(_ => "member")]);
    }

    // The number that a language client knows an item's kind by. Without a kind, a name is most likely something to call.
    private static int ItemKind(string? kind) => kind switch
    {
        "special-form" or "macro" or "command" or "member-form" => 14, // keyword
        "value" or "local" => 6, // variable
        "record-type" => 22, // struct
        "class" or "built-in-type" or "type" => 7,
        "protocol" => 8, // interface
        "namespace" => 9, // module
        "member" => 2, // method
        "keyword" => 12, // value
        _ => 3 // function
    };

    // The names that a document's requires bring in, and those that extensions list. A module's exports are given as
    // alias/name once an alias and slash are typed, and otherwise the :refer names are.
    private IEnumerable<string> ImportedNames(string uri, string typed)
    {
        if (_workspace.Find(uri) is not { } file) return [];
        var names = new List<string>();
        foreach (var require in file.Requires)
        {
            if (require.Alias is { } alias && typed.StartsWith(alias + "/", StringComparison.Ordinal)
                && _workspace.Resolve(file, require) is { } module)
                names.AddRange(module.Exports.Select(e => $"{alias}/{e}"));
            names.AddRange(require.Refer.Select(r => r.Local));
        }

        if (_crossFile.LoadedNames(file) is { } loaded) names.AddRange(loaded);
        foreach (var loader in SharingLoaders(file))
        {
            names.AddRange(loader.Definitions.Where(d => d.SymbolKind != 6).Select(d => d.Name));
            names.AddRange(loader.Requires.SelectMany(r => r.Refer).Select(r => r.Local));
            if (_crossFile.LoadedNames(loader) is { } theirs) names.AddRange(theirs);
        }

        names.AddRange(_workspace.LibrariesOf(uri)?.ListedNames ?? []);
        return names.Distinct().Where(n => n.StartsWith(typed, StringComparison.OrdinalIgnoreCase) && n != typed);
    }

    private static int CursorOffset(TextIndex index, JsonNode? parameters) =>
        index.Offset((int)parameters!["position"]!["line"]!, (int)parameters["position"]!["character"]!);
}
