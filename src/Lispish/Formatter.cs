using System.Text;

namespace Lispish;

/// <summary>
/// Lays out code as it would be by hand: indentation by the kind of form, single spaces, at most one blank line, and
/// closing brackets on the line of what they close. Comments, line breaks and the spelling of tokens are kept.
/// Given a width, it also breaks lines that are longer, where the forms allow it; it never joins lines.
/// </summary>
public static class Formatter
{
    /// <exception cref="ParseException">The text is not well formed.</exception>
    public static string Format(string text, int? width = null) => Format(text, width, Evaluator.CoreForms);

    /// <summary>The same, for code that may use forms that a host has added.</summary>
    internal static string Format(string text, int? width, FormRegistry forms, ILispReader? start = null)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), width, "The width must be positive");
        try
        {
            SourceReading.ReadAll(text, start: start); // so that what follows can take the text to be well formed
        }
        catch (ParseException e)
        {
            e.Code = new SourceText(null, text);
            throw;
        }

        var readers = SourceReaders.Of(text, start);
        if (!readers.Capabilities.HasFlag(ReaderCapabilities.Formatting)) return text;

        var nodes = SyntaxNode.Read(text, readers);
        var writer = new Writer(FormStyles.Of(nodes, forms, text), width ?? int.MaxValue);
        writer.WriteAll(nodes);
        var result = writer.ToString();
        return text.Contains("\r\n") ? result.Replace("\r\n", "\n").Replace("\n", "\r\n") : result;
    }

    /// <summary>Whether all of a text is read by readers that the formatter can lay out.</summary>
    internal static bool CanFormat(string text, ILispReader? start = null) =>
        SourceReaders.Of(text, start).Capabilities.HasFlag(ReaderCapabilities.Formatting);

    private sealed class Writer(FormStyles styles, int width)
    {
        private readonly StringBuilder _out = new();
        private int _column;

        public override string ToString() => _out.ToString();

        public void WriteAll(List<SyntaxNode> nodes)
        {
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                var commas = node.CommasBefore;
                if (i > 0)
                {
                    commas = TrailingCommas(nodes[i - 1], node);
                    if (node.Breaks > 0 || nodes[i - 1].Type == SyntaxNode.Kind.LineComment) NewLine(node.Breaks, 0);
                    else Append(SpaceBefore(node));
                }
                else commas = node.CommasAfterPrevious + commas;

                AppendCommas(commas);
                Write(node, Context.Code, 0);
                Append(node.CommasAtEndOfText);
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

        // Writes the commas that stay at the end of what was written, and gives those that go before the next node. None
        // can be written at the end of a line comment.
        private string TrailingCommas(SyntaxNode previous, SyntaxNode next)
        {
            if (previous.Type == SyntaxNode.Kind.LineComment) return next.CommasAfterPrevious + next.CommasBefore;
            Append(next.CommasAfterPrevious);
            return next.CommasBefore;
        }

        // Commas that start a line, or follow the opening bracket, keep a space after them.
        private void AppendCommas(string commas)
        {
            if (commas.Length > 0) Append(commas + " ");
        }

        // Comments at the end of a line may have been lined up by hand, so keep their spacing.
        private static string SpaceBefore(SyntaxNode node) =>
            node.Type == SyntaxNode.Kind.LineComment && node.Gap.Length > 0 ? node.Gap : " ";

        // How much of a node would go on the current line if it were not broken further, and whether that is all of it.
        // Measuring stops once past the limit, so that a long line is not walked again and again.
        private static (int Width, bool Whole) Measure(SyntaxNode node, int limit)
        {
            if (node.Type is not (SyntaxNode.Kind.List or SyntaxNode.Kind.Prefix))
            {
                var newline = node.Text.IndexOf('\n');
                return newline < 0 ? (node.Text.Length, true) : (newline, false);
            }

            var isList = node.Type == SyntaxNode.Kind.List;
            var total = node.Text.Length;
            for (var i = 0; i < node.Children.Count; i++)
            {
                var child = node.Children[i];
                if (i > 0 && child.Breaks > 0) return (total, false);
                total += child.CommasAfterPrevious.Length + child.CommasBefore.Length;
                if (i > 0) total += SpaceBefore(child).Length;
                var (size, whole) = Measure(child, limit);
                total += size;
                if (!whole || child.Type == SyntaxNode.Kind.LineComment || total > limit) return (total, false);
            }

            return (total + (isList ? 1 : 0), true);
        }

        // Whether the items from one, up to the next line break in the source, go past the width from a column.
        private bool Overflows(List<SyntaxNode> items, int from, int column, int trailing)
        {
            if (width == int.MaxValue) return false;

            for (var i = from; i < items.Count; i++)
            {
                if (i > from && items[i].Breaks > 0) return column > width;
                if (items[i].Type == SyntaxNode.Kind.LineComment) return column > width; // comments may overhang
                column += items[i].CommasAfterPrevious.Length + items[i].CommasBefore.Length;
                if (i > from) column++;
                var (size, whole) = Measure(items[i], width);
                column += size;
                if (!whole) return column > width;
            }

            return column + 1 + trailing > width; // with the closing brackets
        }

        /// <param name="trailing">How many closing brackets follow the node on its line.</param>
        private void Write(SyntaxNode node, Context context, int trailing, FormPart? part = null)
        {
            switch (node.Type)
            {
                case SyntaxNode.Kind.List:
                    WriteList(node, context, trailing, part);
                    break;
                case SyntaxNode.Kind.Prefix:
                    var start = _column;
                    Append(node.Text);
                    var inner = node.Text == "'" || context == Context.Quoted ? Context.Quoted : Context.Code;
                    foreach (var child in node.Children)
                    {
                        if (child.Breaks > 0 && child != node.Children[0]) NewLine(1, start);
                        AppendCommas(child.CommasAfterPrevious + child.CommasBefore);
                        Write(child, inner, trailing);
                        if (child.Type == SyntaxNode.Kind.LineComment) NewLine(1, start + node.Text.Length);
                    }

                    break;
                default:
                    Append(node.Text);
                    break;
            }
        }

        // :name value, and & rest
        private static bool FollowsMarker(List<SyntaxNode> items, int index) =>
            index > 1 && items[index - 1] is { Type: SyntaxNode.Kind.Atom, Text: [':', ..] or "&" };

        // Whether the arguments from the first would fit if they lined up under it, after the head.
        private bool CanLineUp(List<SyntaxNode> items, int first)
        {
            var column = _column + 1;
            for (var i = first; i < items.Count; i++)
            {
                var size = Measure(items[i], width).Width;
                if (items[i] is { Type: SyntaxNode.Kind.Atom, Text: [':', ..] } && i + 1 < items.Count)
                    size += 1 + Measure(items[++i], width).Width;
                if (column + size > width) return false;
            }

            return true;
        }

        private void WriteList(SyntaxNode list, Context context, int trailing, FormPart? part)
        {
            var open = _column;
            Append(list.Text);
            var style = styles.For(list, context, part);
            var parts = styles.PartsOf(list, style, part);
            var items = list.Children;
            int? firstArgument = null;
            var index = 0; // counts the items that are not comments
            var indent = open + 1;

            var tooLong = items.Count > 0 && Overflows(items, 0, _column, trailing);

            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var isComment = item.Type is SyntaxNode.Kind.LineComment or SyntaxNode.Kind.BlockComment;
                indent = style.Body is { } kept
                    ? open + (index > 0 && index <= kept ? 4 : 2)
                    : style.IsData ? open + list.Text.Length : firstArgument ?? open + 1;

                var fromSource = i > 0 && (item.Breaks > 0 || items[i - 1].Type == SyntaxNode.Kind.LineComment);
                if (fromSource) tooLong = Overflows(items, i, indent, trailing);
                var added = i > 0 && !fromSource && tooLong && !isComment && !FollowsMarker(items, i)
                    && (style.CanBreakBefore(index) || index == 1 && style.CanMoveFirstArgument && !CanLineUp(items, i));
                var broken = fromSource || added;
                var commas = i > 0 ? TrailingCommas(items[i - 1], item) : item.CommasAfterPrevious + item.CommasBefore;
                if (broken) NewLine(item.Breaks, indent);
                else if (i > 0) Append(SpaceBefore(item));
                AppendCommas(commas);

                // Arguments line up under the first, if it is on the line of the head.
                if (index == 1 && !isComment && !broken) firstArgument = _column;

                var itsPart = isComment ? null : parts?[index];
                Write(item, isComment ? Context.Code : style.ContextOf(index, itsPart), i == items.Count - 1 ? trailing + 1 : 0,
                    itsPart);
                if (!isComment) index++;
            }

            if (items.Count > 0 && items[^1].Type == SyntaxNode.Kind.LineComment) NewLine(1, indent);
            Append(list.CommasAtEnd);
            Append(list.Closer);
        }
    }
}
