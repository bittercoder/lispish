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
        var helper = new SignatureHelper(Evaluator)
        {
            Forms = FormsFor(uri),
            Imported = ImportedAliases(uri),
            Elsewhere = (name, at) => ImportedFunction(uri, name, at)
        };
        if (helper.WaysAt(text, offset) is not var (lines, chosen)) return null;

        var signatures = new JsonArray();
        foreach (var line in lines)
        {
            var signature = new JsonObject
            {
                ["label"] = line.Label,
                ["parameters"] = new JsonArray([.. line.Parameters.Select(p => (JsonNode)new JsonObject { ["label"] = new JsonArray(p.Start, p.End) })])
            };
            if (line.Hint is { } hint) signature["documentation"] = hint;
            signatures.Add(signature);
        }

        return new JsonObject { ["signatures"] = signatures, ["activeSignature"] = chosen, ["activeParameter"] = lines[chosen].Active };
    }

    // The function that a name stands for, where another file of the workspace defines it.
    private (string Name, List<string> Parameters)? ImportedFunction(string uri, string name, int offset)
    {
        if (_workspace.Find(uri) is not { } file || _crossFile.OriginOf(file, name, offset) is not { } origin
            || origin.File.Uri == file.Uri
            || origin.File.Definitions.FirstOrDefault(d => d.Name == origin.Name && d.SymbolKind == Definitions.Function) is not { } imported
            || ParametersOfDefinition(origin.File.Text, imported) is not { } its)
            return null;
        // A built-in module's function is named as it is written here.
        return (origin.File.IsBuiltIn ? name : its.Name, its.Parameters);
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

    // The name and parameters of a defn, define, defmacro or similar form that is written as a list in the text.
    private static (string Name, List<string> Parameters)? ParametersOfForm(string text, Node form, string name)
    {
        if (TextDefinition.Of(text, form) is not { } definition) return null;
        // (define (name parameter...) ...) says its own name.
        return (definition.Skip == 0 ? name : text[definition.Name.Start..definition.Name.End],
            SignatureHelper.ParametersOf(text, definition));
    }
}
