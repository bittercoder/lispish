namespace Lispish;

// Where the cursor is in a declaration, for completing it and showing how its rules are written.
internal static class RuleHelp
{
    public static bool IsDeclaration(string text, Node node) =>
        node.Children is [var head, ..] && text.AsSpan(head.Start, head.End - head.Start) is "declare"
        && !MacroShape.IsShapeDeclaration(text, node);
}
