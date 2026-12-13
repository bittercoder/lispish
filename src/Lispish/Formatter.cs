using System.Text;

namespace Lispish;

/// <summary>
/// Lays out code as it would be by hand: indentation by the kind of form, single spaces, at most one blank line, and
/// closing brackets on the line of what they close. Comments, line breaks and the spelling of tokens are kept.
/// </summary>
public static class Formatter
{
    /// <exception cref="ParseException">The text is not well formed.</exception>
    public static string Format(string text)
    {
        Parser.ParseAll(text); // so that what follows can take the text to be well formed
        var nodes = SyntaxNode.Read(text);
        var writer = new Writer(FormStyles.Of(nodes));
        writer.WriteAll(nodes);
        var result = writer.ToString();
        return text.Contains("\r\n") ? result.Replace("\r\n", "\n").Replace("\n", "\r\n") : result;
    }

    private sealed class Writer(FormStyles styles)
    {
        private readonly StringBuilder _out = new();
        private int _column;

        public override string ToString() => _out.ToString();

        public void WriteAll(List<SyntaxNode> nodes)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                if (i > 0)
                {
                    if (node.Breaks > 0 || nodes[i - 1].Type == SyntaxNode.Kind.LineComment) NewLine(node.Breaks, 0);
                    else Append(SpaceBefore(node));
                }

                Write(node, Context.Code);
            }

            if (nodes.Count > 0) _out.Append('\n');
        }

        private void Append(string text)
        {
            _out.Append(text);
            var newline = text.LastIndexOf('\n');
            _column = newline < 0 ? _column + text.Length : text.Length - newline - 1;
        }

        private void NewLine(int breaks, int indent)
        {
            _out.Append('\n', Math.Clamp(breaks, 1, 2)).Append(' ', indent);
            _column = indent;
        }

        // Comments at the end of a line may have been lined up by hand, so keep their spacing.
        private static string SpaceBefore(SyntaxNode node) =>
            node.Type == SyntaxNode.Kind.LineComment && node.Gap.Length > 0 ? node.Gap : " ";

        private void Write(SyntaxNode node, Context context)
        {
            switch (node.Type)
            {
                case SyntaxNode.Kind.List:
                    WriteList(node, context);
                    break;
                case SyntaxNode.Kind.Prefix:
                    var start = _column;
                    Append(node.Text);
                    var inner = node.Text == "'" || context == Context.Quoted ? Context.Quoted : Context.Code;
                    foreach (var child in node.Children)
                    {
                        if (child.Breaks > 0 && child != node.Children[0]) NewLine(1, start);
                        Write(child, inner);
                        if (child.Type == SyntaxNode.Kind.LineComment) NewLine(1, start + node.Text.Length);
                    }

                    break;
                default:
                    Append(node.Text);
                    break;
            }
        }

        private void WriteList(SyntaxNode list, Context context)
        {
            var open = _column;
            Append("(");
            var style = styles.For(list, context);
            var items = list.Children;
            int? firstArgument = null;
            var index = 0; // counts the items that are not comments
            var indent = open + 1;

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var isComment = item.Type is SyntaxNode.Kind.LineComment or SyntaxNode.Kind.BlockComment;
                indent = style.Body is { } kept
                    ? open + (index > 0 && index <= kept ? 4 : 2)
                    : style.IsData ? open + 1 : firstArgument ?? open + 1;

                var afterComment = i > 0 && items[i - 1].Type == SyntaxNode.Kind.LineComment;
                if (i > 0 && (item.Breaks > 0 || afterComment)) NewLine(item.Breaks, indent);
                else if (i > 0) Append(SpaceBefore(item));

                // Arguments line up under the first, if it is on the line of the head.
                if (index == 1 && !isComment && item.Breaks == 0) firstArgument = _column;

                Write(item, isComment ? Context.Code : style.ContextOf(index));
                if (!isComment) index++;
            }

            if (items.Count > 0 && items[^1].Type == SyntaxNode.Kind.LineComment) NewLine(1, indent);
            Append(")");
        }
    }
}
