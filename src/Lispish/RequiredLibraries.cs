using System.Collections.Concurrent;
using Lispish.LanguageServer;

namespace Lispish;

// What a text's requires of the modules that ship with Lispish bring into it, read from the modules' own text, so that
// there is help with a name before anything has run.
internal static class RequiredLibraries
{
    public sealed record Export(string Kind, IReadOnlyList<string>? Parameters, string? Doc)
    {
        public string? SignatureAs(string name) =>
            Parameters is null ? null : $"({string.Join(" ", Parameters.Prepend(name))})";
    }

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, Export>> Read = new();

    /// <summary>The names that the text's requires bring, as the text writes them: f/bar through an alias, or bar referred.</summary>
    public static IReadOnlyDictionary<string, Export> In(string text, Syntax syntax)
    {
        var found = new Dictionary<string, Export>(StringComparer.Ordinal);
        var requires = new List<RequireInfo>();
        foreach (var node in syntax.Top)
            if (node is { Head: { } head } && text[head.Start..head.End] == "require"
                && SourceReading.ReadSlice(new SourceText(null, text), node.Start, node.End) is [List form])
                Workspace.CollectRequires(form, requires);

        foreach (var require in requires.Where(r => r.ByName))
        {
            var module = ModuleNames.OfFile(require.Target);
            if (Libraries.PathOf(module) is not { } path) continue;
            var exports = Read.GetOrAdd(path, ExportsOf);
            if (require.Alias is { } alias)
                foreach (var (name, export) in exports)
                    found[$"{alias}/{name}"] = export;
            foreach (var referred in require.Refer)
                if (exports.TryGetValue(referred.Name, out var export))
                    found[referred.Local] = export;
        }

        return found;
    }

    private static IReadOnlyDictionary<string, Export> ExportsOf(string path)
    {
        var text = Libraries.Read(path);
        var forms = Parser.ParseAll(text);
        var exported = forms is [List { Count: 3 } header, ..] && header[2] is List export
            ? export.Skip(1).Select(n => n.ToSyntax()).ToHashSet()
            : [];
        var found = new Dictionary<string, Export>(StringComparer.Ordinal);
        foreach (var node in Syntax.Of(text).Top)
        {
            if (node.Children is not [{ Kind: NodeKind.Atom } head, { Kind: NodeKind.Atom } named, ..]) continue;
            var name = text[named.Start..named.End];
            if (!exported.Contains(name)) continue;
            var kind = text[head.Start..head.End] switch
            {
                "defmacro" => "macro",
                "defrecord" => "record-type",
                "def" => "value",
                "defgeneric" => "generic",
                _ => "function"
            };
            var parameters = TextDefinition.Of(text, node) is { } definition
                ? FormHelp.Parse($"({string.Join(" ", new[] { name }.Concat(definition.Parameters.Children.Select(c => text[c.Start..c.End])))})").Parameters
                : null;
            var doc = SourceReading.ReadSlice(new SourceText(null, text), node.Start, node.End) is [List form]
                ? TextDefinition.Doc(form)
                : null;
            // A later method of a generic does not replace what the generic says.
            found.TryAdd(name, new(kind, parameters, doc));
        }

        return found;
    }
}
