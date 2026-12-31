using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Lispish.LanguageServer;

namespace Lispish;

// What a text's requires of the modules that ship with Lispish bring into it, as the language server's index of them
// has it, so that there is help with a name before anything has run.
internal static class RequiredLibraries
{
    public sealed record Export(string Kind, CallSignature? Signature, string? Doc)
    {
        internal Constraint? Constraint { get; init; }


        public CallSignature? SignatureAs(string name) => Signature is null ? null : Signature with { Name = name, Doc = Doc };
    }

    private static readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, Export>> Modules = new();

    // Asked of one text by completion and by each call around the cursor.
    private static readonly ConditionalWeakTable<string, Dictionary<string, Export>> Texts = new();

    /// <summary>The names that the text's requires bring, as the text writes them: f/bar through an alias, or else bar.</summary>
    public static IReadOnlyDictionary<string, Export> In(string text) => Texts.GetValue(text, Find);

    /// <summary>The requires that the text writes, those of a half-written text included.</summary>
    internal static List<RequireInfo> RequiresIn(string text)
    {
        var requires = new List<RequireInfo>();
        foreach (var node in Syntax.Of(text).Top)
        {
            if (!text.AsSpan(node.Start, node.End - node.Start).Contains("require", StringComparison.Ordinal)) continue;
            foreach (var form in HalfWritten.Forms(text, node.Start, node.End) ?? [])
                if (form is List list)
                    Workspace.CollectRequires(list, requires);
        }

        return requires;
    }

    private static Dictionary<string, Export> Find(string text)
    {
        var requires = RequiresIn(text);
        var found = new Dictionary<string, Export>(StringComparer.Ordinal);
        foreach (var require in requires.Where(r => r.ByName))
        {
            var exports = Modules.GetOrAdd(ModuleNames.OfFile(require.Target), ExportsOf);
            foreach (var (name, export) in Named(require, exports))
                found[name] = export;
        }

        return found;
    }

    /// <summary>What a require brings of a module's exports, by the names that the requiring file writes them.</summary>
    internal static IEnumerable<(string Name, T Export)> Named<T>(RequireInfo require, IReadOnlyDictionary<string, T> exports)
    {
        if (require.Alias is { } alias)
            foreach (var (name, export) in exports)
                yield return ($"{alias}/{name}", export);
        else if (require.Refer.Count == 0)
            foreach (var (name, export) in exports)
                yield return (name, export);
        foreach (var referred in require.Refer)
            if (exports.TryGetValue(referred.Name, out var export))
                yield return (referred.Local, export);
    }

    // A module's source declares no types: what its names take and give is in the language's tables.
    internal static CallSignature Typed(string module, Definition definition, CallSignature signature) =>
        LibraryTypes.Apply($"{module}/{definition.Name}", signature) with { IsFunction = definition.Form != "defmacro" };

    private static IReadOnlyDictionary<string, Export> ExportsOf(string name)
    {
        var found = new Dictionary<string, Export>(StringComparer.Ordinal);
        if (!Libraries.IsReserved(name) || Workspace.BuiltIn(name) is not { } module) return found;
        // One source for them all, so that its readers are worked out once.
        var source = new SourceText(null, module.Text);
        foreach (var definition in module.Definitions.Where(d => module.ExportList.Contains(d.Name)))
        {
            if (SourceReading.ReadSlice(source, definition.Start, definition.End) is not [List form]) continue;
            var kind = definition.Form == "defmacro" ? "macro" : definition.Form == "defconstraint" ? "constraint" : definition.SymbolKind switch
            {
                Definitions.Function => "function",
                Definitions.Struct => "record-type",
                Definitions.Class => "class",
                Definitions.Interface => "protocol",
                _ => "value"
            };
            var signature = kind is "function" or "macro" || definition.Form == "defunion" && kind == "record-type"
                ? Typed(name, definition, CallSignature.ReadAll(TextDefinition.Signature(form, definition.Form, definition.Name))[0])
                : null;
            // A later method of a generic does not replace what the generic says.
            found.TryAdd(definition.Name, new(kind, signature, TextDefinition.Doc(form))
            {
                Constraint = kind == "constraint" ? TextTypes.Constraint(form) : null
            });
        }

        return found;
    }
}
