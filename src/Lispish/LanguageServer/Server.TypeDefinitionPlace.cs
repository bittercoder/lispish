using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

// Where the types of a value are declared.
internal sealed partial class Server
{
    private JsonNode? TypeDefinition(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var position = parameters!["position"]!;
        var offset = index.Offset((int)position["line"]!, (int)position["character"]!);
        var result = new JsonArray();
        if (_workspace.Find(UriOf(parameters)) is not { } file) return result;
        // The name at the cursor, or else the expression whose bracket it is on.
        var at = index.TokenAt(offset) is var (start, _) ? start : offset;
        var found = Ask(file, text, (context, lists) =>
        {
            if (Written(lists.Forms, at, index) is not { } code) return null;
            context.Need(code);
            return context.Inference.TypeOf(code);
        });
        if (found is null) return result;

        foreach (var (module, name) in NamesIn(found.Type).Distinct())
        {
            var (source, declared) = Declaring(file, module, name);
            if (declared is null) continue;
            result.Add(new JsonObject
            {
                ["uri"] = source == file ? UriOf(parameters) : DisplayUri(source.Uri),
                ["range"] = new TextIndex(source.Text).Range(declared.NameStart, declared.NameEnd)
            });
        }

        return result;
    }

    private static Definition? TypeIn(FileInfo from, string name) =>
        from.Named(name).FirstOrDefault(d => d.SymbolKind is 5 or 11 or 23);

    // A type of a named module is looked for there, as this file may have another of the same name.
    private (FileInfo File, Definition? Definition) Declaring(FileInfo file, string module, string name)
    {
        if (module.Length > 0 && module != file.ModuleName)
            return _workspace.Files.FirstOrDefault(f => f.ModuleName == module) is { IsBuiltIn: false } other
                ? (other, TypeIn(other, name))
                : (file, null);
        if (TypeIn(file, name) is { } here) return (file, here);
        return _crossFile.OriginOf(file, name) is { File.IsBuiltIn: false } origin
            ? (origin.File, TypeIn(origin.File, origin.Name))
            : (file, null);
    }
}
