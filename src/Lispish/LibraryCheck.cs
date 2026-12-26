using System.Xml;
using System.Xml.Linq;

namespace Lispish;

/// <summary>
/// What <c>lispish check</c> can tell of a library before it is packed, from a .csproj that embeds .lsp files as
/// site/libraries.md has it: whether each module is named after the package. A .csproj that says it another way is left
/// for loading the package to judge.
/// </summary>
internal static class LibraryCheck
{
    private const string Embedded = "lispish/";

    public static IEnumerable<(string File, Diagnostic Said)> Run(string folder) =>
        Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.csproj").Order(StringComparer.Ordinal).SelectMany(Judge)
            : [];

    private static IEnumerable<(string File, Diagnostic Said)> Judge(string project)
    {
        XDocument read;
        try
        {
            read = XDocument.Load(project);
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        string? Property(string name) =>
            read.Descendants().FirstOrDefault(x => x.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } value
                ? value
                : null;
        var id = Property("PackageId") ?? Property("AssemblyName") ?? Path.GetFileNameWithoutExtension(project);
        // What MSBuild would work out is not worked out here.
        if (id.Contains("$(", StringComparison.Ordinal)) yield break;

        var beside = Path.GetDirectoryName(project)!;
        foreach (var (file, resource) in read.Descendants()
                     .Where(x => x.Name.LocalName == "EmbeddedResource")
                     .SelectMany(item => Resources(beside, item)))
        {
            if (PackageLibrary.NameInPackage(id, resource) is not { } instead) continue;
            var prefix = id.ToLowerInvariant();
            var text = File.ReadAllText(file);
            yield return (file, new Diagnostic("Module not named after the package")
            {
                IsWarning = true,
                Primary = new Label(NameIn(text), $"a module of {id} is named {prefix}, or {prefix}.something"),
                Source = new SourceText(file, text),
                Hint = $"In the package, {PackageLibrary.Rename(resource, instead)}."
            });
        }
    }

    // The files that an item embeds under lispish/, with the names they have there.
    private static IEnumerable<(string File, string Resource)> Resources(string folder, XElement item)
    {
        var include = (string?)item.Attribute("Include");
        var name = (string?)item.Attribute("LogicalName")
                   ?? item.Elements().FirstOrDefault(x => x.Name.LocalName == "LogicalName")?.Value;
        const string PerFile = "%(RecursiveDir)%(Filename).lsp";
        if (include is null || name is null || !name.StartsWith(Embedded, StringComparison.Ordinal)
            || !name.EndsWith(PerFile, StringComparison.Ordinal))
            return [];

        var under = name[Embedded.Length..^PerFile.Length];
        var parts = include.Replace('\\', '/').Split('/');
        if (parts is not [.. var fixedParts, "**", "*.lsp"] || fixedParts.Any(p => p.Contains('*') || p.Contains('$')))
            return [];
        var from = Path.GetFullPath(Path.Combine([folder, .. fixedParts]));
        return Directory.Exists(from)
            ? Directory.GetFiles(from, "*.lsp", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                .Select(file => (file, under + Path.GetRelativePath(from, file).Replace('\\', '/')))
            : [];
    }

    // Where a file says its module's name, or its start if it says none.
    private static SourcePosition NameIn(string text)
    {
        try
        {
            if (Parser.ParseAll(text) is [List { Count: > 1 } first, ..] && Evaluator.Is(first.First, "module")
                && first[1] is Symbol { Position: var at })
                return at;
        }
        catch (ParseException)
        {
            // Check says that of the file already.
        }

        return new SourcePosition(1, 1);
    }
}
