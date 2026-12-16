using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>The quick fixes and small refactors offered for a range of a document.</summary>
internal static class CodeActions
{
    public static JsonArray For(string uri, string text, int start, int end)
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

        try
        {
            Parser.ParseAll(text);
        }
        catch (ParseException e)
        {
            e.Code = new SourceText(null, text);
            var diagnostic = e.Diagnostic;
            var primary = diagnostic.Primary is { } p ? index.Offset(p.At) : index.Offset(new SourcePosition(e.Line, e.Column));
            if (e.Detail.StartsWith("Unterminated list", StringComparison.Ordinal))
            {
                // Where the indentation says the bracket was meant to be, else at the end.
                var at = diagnostic.Secondary.FirstOrDefault(l => l.Text?.Contains("probably missing") == true) is { } missing
                    ? index.Offset(missing.At)
                    : text.TrimEnd().Length;
                if (Touches(primary, primary + 1) || Touches(at, at)) Add("Insert ')'", "quickfix", (at, at, ")"));
            }
            else if (e.Detail.StartsWith("Unterminated string", StringComparison.Ordinal))
            {
                // A string may run over lines, so the quote is taken to be missing at the end of the line that opens it.
                var at = text.IndexOf('\n', primary) is var newline and >= 0 ? newline : text.Length;
                if (at > primary && text[at - 1] == '\r') at--;
                while (at > primary + 1 && text[at - 1] is ' ' or '\t') at--;
                if (Touches(primary, primary + 1)) Add("Close the string with '\"'", "quickfix", (at, at, "\""));
            }
            else if (e.Detail.StartsWith("Unterminated block comment", StringComparison.Ordinal))
            {
                var at = text.TrimEnd().Length;
                if (Touches(primary, primary + 2)) Add("Close the block comment with '|#'", "quickfix", (at, at, " |#"));
            }
            else if (e.Detail.StartsWith("Unexpected ')'", StringComparison.Ordinal) && Touches(primary, primary + 1))
            {
                Add("Remove the extra ')'", "quickfix", (primary, primary + 1, ""));
            }

            return actions;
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
