using System.Xml;
using System.Xml.Linq;

namespace Lispish;

/// <summary>
/// What <c>lispish check</c> can tell of a library before it is packed: whether each module that a .csproj embeds as
/// site/making-libraries.md has it is named after the package. MSBuild is not run, so where a project could say something else,
/// with a condition, an Exclude, an import and the like, it is left alone rather than warned about wrongly. Loading and
/// restoring a package judge what was built.
/// </summary>
internal static class LibraryCheck
{
    public static IEnumerable<(string File, Diagnostic Said)> Run(string folder) =>
        Directory.GetFiles(folder, "*.csproj").Order(StringComparer.Ordinal).SelectMany(Judge);

    /// <summary>What is wrong with the settings of the language that a .csproj has for its files.</summary>
    public static IEnumerable<(string File, Diagnostic Said)> Settings(string folder)
    {
        foreach (var file in Library.MarkedIn(folder))
        {
            if (Load(file, LoadOptions.SetLineInfo) is not { } read || Library.LanguageOf(read) is not { } element)
                continue;
            var clause = Library.LanguageClauseOf(element);
            var wrong = clause is null ? null : LanguageClause.Wrong(clause);
            if (clause is not null && wrong is null) continue;

            var at = (IXmlLineInfo)element;
            yield return (file, new Diagnostic("Wrong language setting")
            {
                IsWarning = true,
                Primary = new Label(new SourcePosition(at.LineNumber, at.LinePosition),
                    wrong?.Detail ?? "language: this value does not read"),
                Source = new SourceText(file, File.ReadAllText(file)),
                Hint = $"Write :types :loose or :types :strict as its Value, as in {Library.LooseMetadata}."
            });
        }
    }

    private static IEnumerable<(string File, Diagnostic Said)> Judge(string project)
    {
        var beside = Path.GetDirectoryName(project)!;
        if (Load(project) is not { } read || !IsPlain(read) || ChangedFromAbove(beside)) yield break;

        var id = Named(read, "PackageId") ?? Named(read, "AssemblyName") ?? Path.GetFileNameWithoutExtension(project);
        // What MSBuild would work out is not worked out here.
        if (id.Contains("$(", StringComparison.Ordinal)) yield break;

        foreach (var (file, resource) in Elements(read, "EmbeddedResource").SelectMany(item => Resources(beside, item)))
        {
            var instead = PackageLibrary.NameInPackage(id, resource);
            if (PackageLibrary.IsReservedFile(resource))
                yield return Warning(file, "Reserved module name", "names that start lispish. are reserved for Lispish",
                    instead is null || Libraries.IsReserved(id.ToLowerInvariant() + ".")
                        ? "Give the package an id that does not start Lispish."
                        : $"In the package, {PackageLibrary.Rename(resource, instead)}.");
            else if (instead is not null)
                yield return Warning(file, "Module not named after the package",
                    PackageLibrary.IsDotted(resource, instead)
                        ? PackageLibrary.Dotted(resource, instead)
                        : $"a module of {id} is named {PackageLibrary.NamingRule(id)}",
                    $"In the package, {PackageLibrary.Rename(resource, instead)}.");
        }
    }

    private static (string File, Diagnostic Diagnostic) Warning(string file, string title, string label, string hint)
    {
        var text = File.ReadAllText(file);
        return (file, new Diagnostic(title)
        {
            IsWarning = true,
            Primary = new Label(NameIn(text), label),
            Source = new SourceText(file, text),
            Hint = hint
        });
    }

    internal static XDocument? Load(string file, LoadOptions options = LoadOptions.None)
    {
        try
        {
            return XDocument.Load(file, options);
        }
        catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static IEnumerable<XElement> Elements(XDocument project, string name) =>
        project.Descendants().Where(x => x.Name.LocalName == name);

    private static string? Named(XDocument project, string property) =>
        Elements(project, property).LastOrDefault()?.Value.Trim() is { Length: > 0 } value ? value : null;

    // Whether what the project says of its id and of what it embeds can be taken as written.
    private static bool IsPlain(XDocument project) =>
        !Elements(project, "Import").Any()
        && !Elements(project, "Choose").Any()
        && new[] { "EmbeddedResource", "LogicalName", "PackageId", "AssemblyName" }.SelectMany(name => Elements(project, name))
            .All(used => !used.AncestorsAndSelf().Any(x => x.Attribute("Condition") is not null
                                                          || x.Name.LocalName == "Target")
                         && used.Attribute("Remove") is null && used.Attribute("Exclude") is null
                         && used.Attribute("Update") is null);

    // Whether a file that MSBuild reads for every project here may change any of that.
    private static bool ChangedFromAbove(string folder)
    {
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at))
            foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets" })
                if (Path.Combine(at, name) is var file && File.Exists(file)
                    && (Load(file) is not { } read
                        || new[] { "Import", "PackageId", "AssemblyName", "EmbeddedResource" }
                            .Any(element => Elements(read, element).Any())))
                    return true;
        return false;
    }

    // The files that an item embeds under lispish/, with the names they have there.
    private static IEnumerable<(string File, string Resource)> Resources(string folder, XElement item)
    {
        var include = (string?)item.Attribute("Include");
        var name = (string?)item.Attribute("LogicalName")
                   ?? item.Elements().FirstOrDefault(x => x.Name.LocalName == "LogicalName")?.Value;
        const string PerFile = "%(RecursiveDir)%(Filename).lsp";
        const string Embedded = PackageLibrary.ResourceFolder;
        if (include is null || include.Contains(';') || name is null
            || !name.StartsWith(Embedded, StringComparison.Ordinal)
            || !name.EndsWith(PerFile, StringComparison.Ordinal))
            return [];

        var under = name[Embedded.Length..^PerFile.Length];
        // What MSBuild would work out is not worked out here.
        if (new[] { "$(", "%(", "@(" }.Any(m => under.Contains(m, StringComparison.Ordinal))) return [];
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
            if (ModuleNames.Declared(Parser.ParseAll(text)) is { Position: var at }) return at;
        }
        catch (ParseException)
        {
            // Check says that of the file already.
        }

        return new SourcePosition(1, 1);
    }
}
