using System.Reflection;

namespace Lispish.Site;

/// <summary>
/// What a page writes in place of a version number, so that no release has to edit it. The tests that read the pages
/// compile this file too.
/// </summary>
public static class DocTokens
{
    private static readonly string Built = typeof(DocTokens).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>
    /// The page with <c>{{version}}</c> as the whole version, <c>{{series}}</c> as what a new project asks for and its
    /// images are tagged with, and <c>{{next}}</c> as the release that has no number yet.
    /// </summary>
    /// <param name="markdown">The page as it is written.</param>
    /// <param name="version">The version to show, or null for the one this was built as.</param>
    public static string Fill(string markdown, string? version = null)
    {
        version ??= Built;
        var series = version.Contains('-') ? version : version[..version.LastIndexOf('.')];
        return markdown
            .Replace("{{version}}", version)
            .Replace("{{series}}", series)
            .Replace("{{next}}", "the next release");
    }
}
