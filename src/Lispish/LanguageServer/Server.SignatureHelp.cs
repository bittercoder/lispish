using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>Signature help: the parameters of the function being called at the cursor.</summary>
internal sealed partial class Server
{
    private JsonNode? SignatureHelp(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var uri = UriOf(parameters);
        var offset = CursorOffset(new TextIndex(text), parameters);
        // In the braces of a template, what is written is code.
        if (Completer.InTemplate(text, offset) is { } code)
        {
            if (code.Length == 0) return null;
            text = code;
        }

        var syntax = Syntax.Of(text);
        if (syntax.InsideCommentOrString(offset)) return null;
        // The call is the innermost list that does not have the cursor on its head.
        for (var list = syntax.ListAround(offset); list is not null; list = list.Parent)
        {
            if (list.Children.Count == 0 || list.Children[0].Kind != NodeKind.Atom) return null;
            var head = list.Children[0];
            if (offset <= head.End) continue; // on the name itself: the call is the one around it
            var name = text[head.Start..head.End];
            // A name that a local has taken is the local's, whatever is known by it elsewhere.
            var local = CompletionScope.Locals(text, syntax, offset, head.Start, FormsFor(uri)).Any(l => l.Name == name);
            // A macro that declares its shape is written as that says, whatever its parameters are.
            var shaped = !local && FormsInText.Of(text, FormsFor(uri), syntax).Find(name) is { FromMacro: true } macro
                ? macro
                : null;
            var written = shaped is not null
                ? [.. FormHelp.Alternatives(MacroShape.Named(shaped, name).Signature).Select(FormHelp.Parse)]
                : ParametersOf(uri, text, head, name) is { } found
                ? [(found.Name, found.Parameters)]
                : local ? [] : FormSignatures(text, list, name);
            if (local && written.Count == 0) return null;
            // Not a call that is known: the call around it is the one that is being written, if there is one.
            if (written.Count == 0)
            {
                if (new Completer(Evaluator) { Imported = ImportedAliases(uri), Forms = FormsFor(uri) }.MethodsNamed(name, text, offset, list) is { } method) return DotNetSignatures(method, list, offset);
                continue;
            }

            // Of two ways of writing a form, the one that fits is the one whose first part is a list if the first argument is.
            var firstIsList = list.Children.Count > 1 && list.Children[1].Kind == NodeKind.List;
            var chosen = Math.Max(0, written.FindIndex(w => w.Parameters.Count > 0 && w.Parameters[0].StartsWith('(') == firstIsList));
            var active = SignatureHelper.ActivePart(FormsInText.Of(text, FormsFor(uri), syntax).Find(name)?.Described, text, list, offset)
                ?? list.Children.Skip(1).Count(c => c.End < offset);
            var signatures = new JsonArray();
            foreach (var (written_name, shown) in written)
            {
                var label = "(" + string.Join(" ", new[] { written_name }.Concat(shown)) + ")";
                var labels = new JsonArray();
                var from = written_name.Length + 2;
                foreach (var parameter in shown)
                {
                    labels.Add(new JsonObject { ["label"] = new JsonArray(from, from + parameter.Length) });
                    from += parameter.Length + 1;
                }

                signatures.Add(new JsonObject { ["label"] = label, ["parameters"] = labels });
            }

            var chosenParameters = written[chosen].Parameters;
            if (FormHelp.Repeats(chosenParameters)) active = Math.Min(active, chosenParameters.Count - 1);
            return new JsonObject { ["signatures"] = signatures, ["activeSignature"] = chosen, ["activeParameter"] = active };
        }

        return null;
    }

    // A .NET method, with a signature for each of its overloads, the one that fits chosen.
    private static JsonObject DotNetSignatures((string Name, List<List<string>> Overloads, int Skip) method, Node list, int offset)
    {
        var (lines, chosen) = SignatureHelper.DotNetLines(method, list, offset);
        var signatures = new JsonArray();
        foreach (var line in lines)
            signatures.Add(new JsonObject
            {
                ["label"] = line.Label,
                ["parameters"] = new JsonArray([.. line.Parameters.Select(p => (JsonNode)new JsonObject { ["label"] = new JsonArray(p.Start, p.End) })])
            });

        return new JsonObject { ["signatures"] = signatures, ["activeSignature"] = chosen, ["activeParameter"] = lines[chosen].Active };
    }

    // How a member of a class body or a special form is written, in each way that its signature gives.
    private List<(string Name, List<string> Parameters)> FormSignatures(string text, Node list, string name)
    {
        var signature = FormHelp.MemberForm(text, list)?.Signature ?? Evaluator.FormOf(name)?.Signature;
        return signature is null ? [] : [.. FormHelp.Alternatives(signature).Select(FormHelp.Parse)];
    }

    // The name and parameters of what is called: a local or imported definition, else a built-in.
    private (string Name, List<string> Parameters)? ParametersOf(string uri, string text, Node head, string name)
    {
        var resolution = ResolverOf(uri, text)?.Resolve(head.Start);
        if (resolution is { IsLocal: true }) return null;
        // What starts the head is an alias, as in Alias.Member, which is not what is called.
        if (resolution is not null && resolution.Name != name && AliasNamed(uri, text, resolution.Name) is not null) return null;
        var bare = name;
        if (Definitions.Find(text, KnownForms).FirstOrDefault(d => d.Name == name && d.SymbolKind is 12) is { } own)
            return ParametersOfDefinition(text, own);
        if (OriginAt(uri, head.Start) is { } origin)
        {
            bare = origin.Name;
            if (origin.File.Definitions.FirstOrDefault(d => d.Name == origin.Name && d.SymbolKind is 12) is { } imported)
                // A built-in module's function is named as it is written here.
                return ParametersOfDefinition(origin.File.Text, imported) is { } its && origin.File.IsBuiltIn
                    ? (name, its.Parameters)
                    : ParametersOfDefinition(origin.File.Text, imported);
        }

        if (Evaluator.Describe(bare) is (_, { } signature) && signature.Length > 2)
        {
            var words = signature[1..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return (name, Join(words.Skip(1)));
        }

        return null;
    }

    // Parameters as words, with "&" joined to the name after it.
    private static List<string> Join(IEnumerable<string> words)
    {
        var result = new List<string>();
        var rest = false;
        foreach (var word in words)
        {
            if (rest) result[^1] += " " + word;
            else result.Add(word);
            rest = word == "&" && !rest;
        }

        return result;
    }

    private static (string Name, List<string> Parameters)? ParametersOfDefinition(string text, Definition definition)
    {
        var form = Syntax.Of(text).Top.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start == definition.Start);
        return form is null ? null : ParametersOfForm(text, form, definition.Name);
    }

    // The parameters of a define, defmacro or similar form that is written as a list in the text.
    private static (string Name, List<string> Parameters)? ParametersOfForm(string text, Node form, string name)
    {
        if (form.Children.Count < 2) return null;
        Node? list = null;
        if (form.Children[1].Kind == NodeKind.List) list = form.Children[1]; // (define (name params) ...)
        else if (form.Children.Count > 2 && form.Children[2] is { Kind: NodeKind.List } third)
            list = third.Children.Count > 1 && third.Children[0].Kind == NodeKind.Atom && text[third.Children[0].Start..third.Children[0].End] == "lambda"
                && third.Children[1].Kind == NodeKind.List
                ? third.Children[1] // (define name (lambda (params) ...))
                : form.Children[0] is var h && text[h.Start..h.End] == "define" ? null : third; // (defmacro name (params) ...)
        if (list is null) return null;
        var words = list.Children.Select(c => text[c.Start..c.End]).ToList();
        if (form.Children[1].Kind == NodeKind.List)
        {
            if (words.Count == 0) return null;
            return (words[0], Join(words.Skip(1)));
        }

        return (name, Join(words));
    }
}
