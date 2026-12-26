namespace Lispish;

/// <summary>The brackets that the tools which only scan text pair up, and the kind of node that each pair makes.</summary>
internal static class BracketPairs
{
    public const string Openers = "([{";
    public const string Closers = ")]}";

    private static readonly string[] OpenerTexts = ["(", "[", "{"], CloserTexts = [")", "]", "}"];
    private static readonly NodeKind[] Kinds = [NodeKind.List, NodeKind.Vector, NodeKind.Braces];

    public static bool IsOpener(char c) => Openers.Contains(c);
    public static bool IsCloser(char c) => Closers.Contains(c);

    public static char CloserOf(char opener) => Closers[Openers.IndexOf(opener)];
    public static char CloserOf(NodeKind kind) => Closers[Array.IndexOf(Kinds, kind)];
    public static NodeKind KindOf(char opener) => Kinds[Openers.IndexOf(opener)];

    public static string OpenerText(char opener) => OpenerTexts[Openers.IndexOf(opener)];
    public static string CloserText(char opener) => CloserTexts[Openers.IndexOf(opener)];
}
