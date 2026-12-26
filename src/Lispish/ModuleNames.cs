namespace Lispish;

/// <summary>The file that a module's name stands for, and back: <c>acme.strings</c> is <c>acme/strings.lsp</c>.</summary>
internal static class ModuleNames
{
    public static string ToFile(string module) => module.Replace('.', '/') + ".lsp";

    public static string OfFile(string file) => file[..^".lsp".Length].Replace('/', '.');
}
