namespace Lispish;

/// <summary>
/// What in a project's folder is part of the project, for whatever goes through one: publish, check, test, fmt, upgrade
/// and the language server.
/// </summary>
internal static class ProjectFiles
{
    // Made by a build or a package manager.
    private static readonly string[] Built = ["bin", "obj", "node_modules"];

    private const string NugetConfig = "nuget.config";

    /// <summary>
    /// Whether a folder may hold the project's own files. A hidden one belongs to a tool, and a published one is a copy.
    /// </summary>
    public static bool IsSourceFolder(string folder) =>
        Path.GetFileName(folder) is var name && !name.StartsWith('.') && !Built.Contains(name) && !Publish.Holds(folder);

    /// <summary>
    /// Whether a file is the project's own. A hidden one belongs to a tool, and like a nuget.config may hold secrets.
    /// </summary>
    public static bool IsSourceFile(string file) =>
        Path.GetFileName(file) is var name && !name.StartsWith('.')
        && !name.Equals(NugetConfig, StringComparison.OrdinalIgnoreCase);

    /// <summary>The same, as the lines of a .dockerignore.</summary>
    public static IEnumerable<string> DockerIgnore =>
    [
        "**/.*",
        .. Built.Select(name => $"**/{name}/"),
        // In any case of letters, as IsSourceFile has it.
        "**/" + string.Concat(NugetConfig.Select(c => char.IsLetter(c) ? $"[{char.ToUpperInvariant(c)}{c}]" : $"{c}"))
    ];
}
