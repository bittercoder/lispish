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
            Elsewhere = (name, at) => ImportedFunction(uri, name, at),
            RequiredConstraints = () => RequiredConstraints(uri)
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
            if (new[] { line.Hint, line.Result }.OfType<string>().ToList() is { Count: > 0 } said)
                signature["documentation"] = string.Join("\n\n", said);
            signatures.Add(signature);
        }

        return new JsonObject { ["signatures"] = signatures, ["activeSignature"] = chosen, ["activeParameter"] = lines[chosen].Active };
    }

    // The function that a name stands for, where another file of the workspace defines it.
    private CallSignature? ImportedFunction(string uri, string name, int offset)
    {
        if (_workspace.Find(uri) is not { } file || _crossFile.OriginOf(file, name, offset) is not { } origin
            || origin.File.Uri == file.Uri
            || origin.File.Definitions.FirstOrDefault(d => d.Name == origin.Name && d.SymbolKind is Definitions.Function or Definitions.Struct) is not { } imported
            || SignatureOfDefinition(origin.File.Text, imported) is not { } its)
            return null;
        // A built-in module's function is named as it is written here.
        return origin.File.IsBuiltIn
            ? RequiredLibraries.Typed(origin.File.ModuleName!, imported, its) with { Name = name }
            : its;
    }

    private static CallSignature? SignatureOfDefinition(string text, Definition definition)
    {
        var form = Syntax.Of(text).Top.FirstOrDefault(n => n.Kind == NodeKind.List && n.Start == definition.Start);
        return form is null ? null : SignatureOfForm(text, form, definition.Name);
    }

    // The signature of a defn, define, defmacro or similar form that is written as a list in the text.
    private static CallSignature? SignatureOfForm(string text, Node form, string name)
    {
        // (deftype name :distinct type) makes its values from the one that they hold.
        if (form.Head is { } head && Evaluator.Unprefixed(text[head.Start..head.End]) == "deftype"
            && form.Children.Any(c => text[c.Start..c.End] == ":distinct"))
            return CallSignature.Of(name, ["value"]);
        if ((TextDefinition.Case(text, form, name) ?? TextDefinition.Of(text, form)) is not { } definition) return null;
        // (define (name parameter...) ...) says its own name.
        return SignatureHelper.SignatureOf(
            definition.Skip == 0 ? name : text[definition.Name.Start..definition.Name.End], text, definition);
    }
}
