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
        var uri = UriOf(parameters);
        var resolution = ResolverOf(uri, text)?.Resolve(offset)
            ?? throw new RpcException(RpcException.RequestFailed, "There is no name here to rename");
        var at = resolution.Occurrences.First(o => o.Range.Start <= offset && offset <= o.Range.End);
        if (resolution is { IsLocal: true, Name: ['%', ..], Declaration: null })
            throw new RpcException(RpcException.RequestFailed,
                $"'{resolution.Name}' is an argument of #(), which cannot be renamed; write (fn [name] ...) to give it a name");
        var packaged = _workspace.Find(uri) is { IsPackaged: true } copy ? copy
            : !resolution.IsLocal && NameOriginAt(uri, offset) is { File.IsPackaged: true } there ? there.File
            : null;
        if (packaged is not null)
            throw new RpcException(RpcException.RequestFailed,
                $"'{resolution.Name}' comes from the package {PackagePath.Split(packaged.Uri).Id}, "
                + "so it cannot be renamed");
        // (import (Namespace Type)) makes no name of its own, so to change it would name another type.
        if (!resolution.IsLocal && AliasNamed(uri, text, resolution.Name) is var (file, alias)
            && file is not null && !file.Text[alias.Start..alias.End].Contains(":as", StringComparison.Ordinal))
            throw new RpcException(RpcException.RequestFailed,
                $"'{resolution.Name}' is the type's own name, so it cannot be renamed; to use another, write (import {alias.Aliased} :as Name)");
        // The uses in a file that does not parse cannot all be found, the definition among them.
        if (!resolution.IsLocal && NameOriginAt(uri, offset) is { } defined && !HalfWritten.Of(defined.File.Text).IsWhole)
            throw new RpcException(RpcException.RequestFailed,
                $"'{resolution.Name}' cannot be renamed while {FileName(defined.File)}, which defines it, does not parse");
        // A name that other files write is renamed in all of them, so its writing is just the name after any alias.
        if (!resolution.IsLocal && AcrossFiles(parameters, offset) is { } origin)
        {

            // Written unqualified, even under a local name from :rename, the writing is the name as it stands.
            if (!resolution.Name.Contains('/')) return (resolution, at, index, text);
            var member = at.Range.Start + resolution.Name.Length - origin.Name.Length;
            return (resolution with { Name = origin.Name }, at with { Range = new TextRange(member, at.Range.End) }, index, text);
        }

        if (!resolution.IsLocal && resolution.Declaration is null && NameOriginAt(UriOf(parameters), offset) is null)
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
        if (!resolution.IsLocal && newName.AsSpan().IndexOfAny('.', '<') >= 0
            && AliasNamed(UriOf(parameters), text, resolution.Name) is not null)
            throw new RpcException(RpcException.InvalidParams, $"'{newName}' cannot name a type: an alias cannot have a dot or a <");
        if (!resolution.IsLocal && AcrossFiles(parameters, CursorOffset(index, parameters)) is { } origin)
            return RenameAcrossFiles(origin, newName);

        var places = resolution.Occurrences.Select(o => o.Range).ToList();
        if (newName != resolution.Name)
        {
            if (Evaluator.Describe(newName) is not null)
                throw new RpcException(RpcException.RequestFailed, $"'{newName}' is a built-in name and cannot be used here");
            CheckMeaning(UriOf(parameters), text, places, resolution.Name, newName);
        }

        var edits = new JsonArray();
        foreach (var place in places)
            edits.Add(new JsonObject { ["range"] = index.Range(place.Start, place.End), ["newText"] = newName });
        var uri = UriOf(parameters);
        return new JsonObject { ["changes"] = new JsonObject { [uri] = edits } };
    }

    // The origin of the global under the cursor if renaming it changes more than the one document.
    private Origin? AcrossFiles(JsonNode? parameters, int offset)
    {
        var uri = UriOf(parameters);
        if (NameOriginAt(uri, offset) is not { } origin) return null;
        var sites = _crossFile.Sites(origin);
        return sites.All(s => s.File.Uri == Workspace.Canonical(uri)) ? null : origin;
    }

    private JsonNode? RenameAcrossFiles(Origin origin, string newName)
    {
        var edits = _crossFile.Sites(origin).Where(s => s.Editable).GroupBy(s => s.File).ToList();
        if (newName != origin.Name)
        {
            if (Evaluator.Describe(newName) is not null)
                throw new RpcException(RpcException.RequestFailed, $"'{newName}' is a built-in name and cannot be used here");
            if (_crossFile.SharedWithAnother(origin, edits.Select(g => g.Key)) is var (shared, other))
            {
                var (loaded, program) = (FileName(shared), FileName(other));
                throw new RpcException(RpcException.RequestFailed,
                    $"Cannot rename '{origin.Name}' to '{newName}': {loaded} uses '{origin.Name}', and {program}, which loads {loaded}, "
                    + $"gets a different '{origin.Name}', so renaming it would break {program}; "
                    + "rename that one by hand, or give one of them another name first");
            }

            foreach (var group in edits)
            {
                var whole = group.Select(s => s.Range).Where(r => group.Key.Text[r.Start..r.End] == origin.Name && !IsQualified(group.Key.Text, r)).ToList();
                if (whole.Count > 0) CheckMeaning(group.Key.Uri, group.Key.Text, whole, origin.Name, newName);
            }
        }

        var changes = new JsonObject();
        foreach (var group in edits)
        {
            var index = new TextIndex(group.Key.Text);
            var array = new JsonArray();
            foreach (var site in group.OrderBy(s => s.Range.Start))
                array.Add(new JsonObject { ["range"] = index.Range(site.Range.Start, site.Range.End), ["newText"] = newName });
            changes[DisplayUri(group.Key.Uri)] = array;
        }

        return new JsonObject { ["changes"] = changes };
    }

    private static string FileName(FileInfo file) => Path.GetFileName(new Uri(file.Uri).LocalPath);

    // Whether a name is written after an alias and a slash.
    private static bool IsQualified(string text, TextRange range) => range.Start > 0 && text[range.Start - 1] == '/';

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
    private void CheckMeaning(string uri, string text, List<TextRange> places, string oldName, string newName)
    {
        var delta = newName.Length - oldName.Length;
        var renamed = text;
        foreach (var place in places.OrderByDescending(p => p.Start))
            renamed = renamed[..place.Start] + newName + renamed[place.End..];
        var shifted = places.Select((p, i) => new TextRange(p.Start + delta * i, p.Start + delta * i + newName.Length)).ToList();

        // An alias from another file is renamed there too.
        var imported = ImportedAliases(uri).Keys.ToList();
        if (imported.Contains(oldName)) imported.Add(newName);
        var again = SymbolResolver.TryCreate(renamed, FormsFor(uri), imported)?.Resolve(shifted[0].Start);
        if (again is not null && again.Occurrences.Select(o => o.Range).SequenceEqual(shifted)) return;

        var clash = again is not null && again.Occurrences.Count > shifted.Count
            ? $"'{newName}' is already used where '{oldName}' is, so renaming would capture or merge with it"
            : $"renaming to '{newName}' would change what a name means, because '{newName}' is bound or used in a scope that sees '{oldName}'";
        throw new RpcException(RpcException.RequestFailed, $"Cannot rename '{oldName}' to '{newName}': {clash}");
    }
}
