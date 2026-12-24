using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>The quick fixes and small refactors offered for a range of a document.</summary>
internal static class CodeActions
{
    public static JsonArray For(string uri, string text, int start, int end, IReadOnlyList<Finding> findings)
    {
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
            var (from, to) = (index.Offset((int)finding.Diagnostic["range"]!["start"]!["line"]!, (int)finding.Diagnostic["range"]!["start"]!["character"]!),
                index.Offset((int)finding.Diagnostic["range"]!["end"]!["line"]!, (int)finding.Diagnostic["range"]!["end"]!["character"]!));
            // Offered where the diagnostic is, and where the change would be made.
            if (!Touches(from, to) && !fix.Edits.Any(e => Touches(e.Start, e.End))) continue;
            Add(fix.Title, "quickfix", [.. fix.Edits]);
            var action = actions[^1]!;
            action["diagnostics"] = new JsonArray(finding.Diagnostic.DeepClone());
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
        if (syntax.Top.FirstOrDefault() is { Kind: NodeKind.List, Children: [{ } head, _, { Kind: NodeKind.List } exports] }
            && text[head.Start..head.End] == "module" && exports.Children.Count > 0)
        {
            var exported = exports.Children.Skip(1).Select(c => text[c.Start..c.End]).ToHashSet();
            foreach (var definition in Definitions.Find(text).Where(d => d.SymbolKind != 6 && Touches(d.Start, d.End)))
            {
                if (exported.Contains(definition.Name)) continue;
                var at = exports.Children[^1].End;
                Add($"Add '{definition.Name}' to the export list", "quickfix", (at, at, " " + definition.Name));
            }
        }

        var format = Formatting.RangeEdits(text, start, end);
        if (format.Count > 0)
        {
            var (from, to) = (index.Offset((int)format[0]!["range"]!["start"]!["line"]!, (int)format[0]!["range"]!["start"]!["character"]!),
                index.Offset((int)format[0]!["range"]!["end"]!["line"]!, (int)format[0]!["range"]!["end"]!["character"]!));
            Add("Format this form", "refactor.rewrite", (from, to, (string)format[0]!["newText"]!));
        }

        return actions;
    }
}
