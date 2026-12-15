using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>Renaming a name within the document.</summary>
internal sealed partial class Server
{
    // The writing of a name under the cursor that can be renamed, with what it means.
    private (Resolution Resolution, Occurrence At, TextIndex Index, string Text) RenameTarget(JsonNode? parameters)
    {
        var text = TextOf(parameters);
        var index = new TextIndex(text);
        var offset = CursorOffset(index, parameters);
        var resolution = SymbolResolver.TryCreate(text)?.Resolve(offset)
            ?? throw new RpcException(RpcException.RequestFailed, "There is no name here to rename");
        var at = resolution.Occurrences.First(o => o.Range.Start <= offset && offset <= o.Range.End);
        if (!resolution.IsLocal && resolution.Declaration is null)
            throw new RpcException(RpcException.RequestFailed,
                $"'{resolution.Name}' is a built-in or is not defined in this document, so it cannot be renamed");
        return (resolution, at, index, text);
    }

    private JsonNode? PrepareRename(JsonNode? parameters)
    {
        var (resolution, at, index, _) = RenameTarget(parameters);
        return new JsonObject { ["range"] = index.Range(at.Range.Start, at.Range.End), ["placeholder"] = resolution.Name };
    }

    private JsonNode? Rename(JsonNode? parameters)
    {
        var (resolution, _, index, text) = RenameTarget(parameters);
        var newName = (string?)parameters!["newName"] ?? "";
        RequireSymbol(newName);

        var places = resolution.Occurrences.Select(o => o.Range).ToList();
        if (newName != resolution.Name)
        {
            if (Evaluator.Describe(newName) is not null)
                throw new RpcException(RpcException.RequestFailed, $"'{newName}' is a built-in name and cannot be used here");
            CheckMeaning(text, places, resolution.Name, newName);
        }

        var edits = new JsonArray();
        foreach (var place in places)
            edits.Add(new JsonObject { ["range"] = index.Range(place.Start, place.End), ["newText"] = newName });
        var uri = (string)parameters["textDocument"]!["uri"]!;
        return new JsonObject { ["changes"] = new JsonObject { [uri] = edits } };
    }

    // A name must read back as one plain symbol, by the language's own reader.
    private static void RequireSymbol(string name)
    {
        try
        {
            if (Parser.ParseAll(name) is [Symbol { Package: null } symbol] && symbol.Name == name && !name.Contains(':') && (name == "/" || !name.Contains('/')))
                return;
        }
        catch (ParseException)
        {
        }

        throw new RpcException(RpcException.InvalidParams, $"'{name}' is not a legal name: it must read as a single plain symbol");
    }

    // Renames in a copy and reads it again: every place must still mean exactly one thing together, which is not so if the
    // new name is already in use in the scope, would capture a use of another binding, or would be captured by one.
    private static void CheckMeaning(string text, List<TextRange> places, string oldName, string newName)
    {
        var delta = newName.Length - oldName.Length;
        var renamed = text;
        foreach (var place in places.OrderByDescending(p => p.Start))
            renamed = renamed[..place.Start] + newName + renamed[place.End..];
        var shifted = places.Select((p, i) => new TextRange(p.Start + delta * i, p.Start + delta * i + newName.Length)).ToList();

        var again = SymbolResolver.TryCreate(renamed)?.Resolve(shifted[0].Start);
        if (again is not null && again.Occurrences.Select(o => o.Range).SequenceEqual(shifted)) return;

        var clash = again is not null && again.Occurrences.Count > shifted.Count
            ? $"'{newName}' is already used where '{oldName}' is, so renaming would capture or merge with it"
            : $"renaming to '{newName}' would change what a name means, because '{newName}' is bound or used in a scope that sees '{oldName}'";
        throw new RpcException(RpcException.RequestFailed, $"Cannot rename '{oldName}' to '{newName}': {clash}");
    }
}
