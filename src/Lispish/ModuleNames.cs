namespace Lispish;

/// <summary>The file that a module's name stands for, and back: <c>acme.strings</c> is <c>acme/strings.lsp</c>.</summary>
internal static class ModuleNames
{
    public static string ToFile(string module) => module.Replace('.', '/') + ".lsp";

    /// <summary>The name in the module form that a file starts with, or null if it starts with none.</summary>
    public static Symbol? Declared(IReadOnlyList<SExprBase> forms) =>
        forms is [List { Count: > 1 } first, ..] && Evaluator.Is(first.First, "module") ? first[1] as Symbol : null;

    public static string OfFile(string file) => file[..^".lsp".Length].Replace('/', '.');
}
