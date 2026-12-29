using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Lispish.LanguageServer;

namespace Lispish;

// What a text's requires of the modules that ship with Lispish bring into it, as the language server's index of them
// has it, so that there is help with a name before anything has run.
internal static class RequiredLibraries
{
    public sealed record Export(string Kind, IReadOnlyList<string>? Parameters, string? Doc)
    {
        public string? SignatureAs(string name) =>
            Parameters is null ? null : $"({string.Join(" ", Parameters.Prepend(name))})";
    }

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, Export>> Modules = new();

    // Asked of one text by completion and by each call around the cursor.
    private static readonly ConditionalWeakTable<string, Dictionary<string, Export>> Texts = new();

    /// <summary>The names that the text's requires bring, as the text writes them: f/bar through an alias, or else bar.</summary>
    public static IReadOnlyDictionary<string, Export> In(string text) => Texts.GetValue(text, Find);

    private static Dictionary<string, Export> Find(string text)
    {
        var requires = new List<RequireInfo>();
        foreach (var node in Syntax.Of(text).Top)
        {
            if (!text.AsSpan(node.Start, node.End - node.Start).Contains("require", StringComparison.Ordinal)) continue;
            try
            {
                foreach (var form in SourceReading.ReadAll(text[node.Start..node.End], start: SourceReading.At(text, node.Start)).Forms)
                    if (form is List list)
                        Workspace.CollectRequires(list, requires);
            }
            catch (ParseException)
            {
                // It is still being written.
            }
        }

        var found = new Dictionary<string, Export>(StringComparer.Ordinal);
        foreach (var require in requires.Where(r => r.ByName))
        {
            var exports = Modules.GetOrAdd(ModuleNames.OfFile(require.Target), ExportsOf);
            if (require.Alias is { } alias)
                foreach (var (name, export) in exports)
                    found[$"{alias}/{name}"] = export;
            else if (require.Refer.Count == 0)
                foreach (var (name, export) in exports)
                    found[name] = export;
            foreach (var referred in require.Refer)
                if (exports.TryGetValue(referred.Name, out var export))
                    found[referred.Local] = export;
        }

        return found;
    }

    private static IReadOnlyDictionary<string, Export> ExportsOf(string name)
    {
        var found = new Dictionary<string, Export>(StringComparer.Ordinal);
        if (!Libraries.IsReserved(name) || Workspace.BuiltIn(name) is not { } module) return found;
        // One source for them all, so that its readers are worked out once.
        var source = new SourceText(null, module.Text);
        foreach (var definition in module.Definitions.Where(d => module.ExportList.Contains(d.Name)))
        {
            if (SourceReading.ReadSlice(source, definition.Start, definition.End) is not [List form]) continue;
            var kind = definition.Form == "defmacro" ? "macro" : definition.SymbolKind switch
            {
                Definitions.Function => "function",
                Definitions.Struct => "record-type",
                Definitions.Class => "class",
                Definitions.Interface => "protocol",
                _ => "value"
            };
            var parameters = kind is "function" or "macro"
                ? FormHelp.Parse(TextDefinition.Signature(form, definition.Form, definition.Name)).Parameters
                : null;
            // A later method of a generic does not replace what the generic says.
            found.TryAdd(definition.Name, new(kind, parameters, TextDefinition.Doc(form)));
        }

        return found;
    }
}
