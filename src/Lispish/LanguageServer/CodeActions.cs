using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>A change of the text that is offered by name.</summary>
internal sealed record Refactoring(string Title, string Kind, (int From, int To, string NewText)[] Edits);

/// <summary>The quick fixes and small refactors offered for a range of a document.</summary>
internal static class CodeActions
{
    public static JsonArray For(
        string uri, string text, int start, int end, IReadOnlyList<Finding> findings, FormRegistry forms,
        IEnumerable<Refactoring> refactorings)
    {
        // What is offered here is written as s-expressions.
        if (!SourceReading.CapabilitiesOf(text).HasFlag(ReaderCapabilities.SourceFixes)) return [];
        var index = new TextIndex(text);
        var actions = new JsonArray();
        void Add(string title, string kind, params (int From, int To, string NewText)[] edits) => actions.Add(new JsonObject
        {
            ["title"] = title,
            ["kind"] = kind,
            ["edit"] = new JsonObject
            {
                ["changes"] = new JsonObject
                {
                    [uri] = new JsonArray([.. edits.Select(e => (JsonNode)new JsonObject
                    {
                        ["range"] = index.Range(e.From, e.To),
                        ["newText"] = e.NewText
                    })])
                }
            }
        });
        bool Touches(int from, int to) => start <= to && end >= from;

        foreach (var finding in findings)
        foreach (var fix in finding.Fixes)
        {
            var (from, to) = finding.Range;
            // Offered where the diagnostic is, and where the change would be made.
            if (!Touches(from, to) && !fix.Edits.Any(e => Touches(e.Start, e.End))) continue;
            Add(fix.Title, "quickfix", [.. fix.Edits]);
            var action = actions[^1]!;
            action["diagnostics"] = new JsonArray(finding.ToJson(uri, index));
            if (fix.Confidence == Confidence.Certain) action["isPreferred"] = true;
        }

        try
        {
            Parser.ParseAll(text);
        }
        catch (ParseException)
        {
            return actions; // What does not parse has nothing to export or format.
        }

        var syntax = Syntax.Of(text);
        if (syntax.Top.FirstOrDefault() is { Kind: NodeKind.List, Children: [{ } head, _, .., { IsSequence: true } exports] }
            && text[head.Start..head.End] == "module" && exports.Children.Count > 0
            && text[exports.Children[0].Start..exports.Children[0].End] == "export")
        {
            var exported = exports.Children.Skip(1).Select(c => text[c.Start..c.End]).ToHashSet();
            foreach (var definition in Definitions.Find(text, forms).Where(d => d.SymbolKind != 6 && Touches(d.Start, d.End)))
            {
                if (exported.Contains(definition.Name)) continue;
                var at = exports.Children[^1].End;
                Add($"Add '{definition.Name}' to the export list", "quickfix", (at, at, " " + definition.Name));
            }
        }

        AddReturns(text, syntax, Touches, (at, type) => Add($"Add :returns {type}", "refactor.rewrite", (at, at, " :returns " + type)));

        foreach (var refactoring in refactorings) Add(refactoring.Title, refactoring.Kind, refactoring.Edits);

        var format = Formatting.RangeEdits(text, start, end, forms);
        if (format.Count > 0)
        {
            var (from, to) = (index.Offset((int)format[0]!["range"]!["start"]!["line"]!, (int)format[0]!["range"]!["start"]!["character"]!),
                index.Offset((int)format[0]!["range"]!["end"]!["line"]!, (int)format[0]!["range"]!["end"]!["character"]!));
            Add("Format this form", "refactor.rewrite", (from, to, (string)format[0]!["newText"]!));
        }

        return actions;
    }

    // For a function that does not say what it returns, where its last form is a literal or a call of a function of
    // this text that says what it returns.
    private static void AddReturns(string text, Syntax syntax, Func<int, int, bool> touches, Action<int, string> add)
    {
        bool IsDefn(Node n) => n.Head is { } head && DefinitionHeads.IsDefn(text[head.Start..head.End]);
        if (!syntax.Top.Any(n => IsDefn(n) && touches(n.Start, n.End))) return;
        var lists = new SourceLists(text);
        var functions = syntax.Top.Where(IsDefn)
            .Select(n => (Node: n, Form: lists.At(n.Start)))
            .Where(f => f.Form is not null && f.Form.Count == f.Node.Children.Count)
            .Select(f => (f.Node, Form: f.Form!, At: DefnLayout.ParametersAt(f.Form!)))
            .Where(f => f.Form.Count > f.At)
            .ToList();
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (node, form, at) in functions)
            if (DefnLayout.AfterReturns(form, at + 1) > at + 1 && form[1] is Symbol name
                && !DefinitionHeads.IsAsync(text[node.Head!.Start..node.Head.End]))
            {
                var type = node.Children[at + 2];
                declared[name.Name] = text[type.Start..type.End];
            }

        HashSet<int>? locals = null;
        TextIndex? index = null;
        // A parameter or local that has the name of a function is not that function.
        bool IsLocal(Symbol called)
        {
            locals ??= SymbolResolver.TryCreate(text)?.Uses.Where(u => u.IsLocal).Select(u => u.Range.Start).ToHashSet() ?? [];
            index ??= new TextIndex(text);
            return locals.Contains(index.Offset(called.Position));
        }

        foreach (var (node, form, at) in functions)
        {
            if (!touches(node.Start, node.End) || form.Count <= at + 1 || DefnLayout.AfterReturns(form, at + 1) > at + 1) continue;
            var result = form.Last() switch
            {
                var literal when Inference.LiteralName(literal) is { } name => name,
                List { IsEmpty: false, First: Symbol called } when !IsLocal(called) => declared.GetValueOrDefault(called.Name),
                _ => null
            };
            if (result is not null) add(node.Children[at].End, result);
        }
    }
}
