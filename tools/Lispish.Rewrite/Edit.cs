using System.Text;

namespace Lispish.Rewrite;

internal enum Category { Defs, Params, Bindings, Vectors, Unquote, Chars, Indent }

/// <summary>Part of what an edit puts in: new text, text that is moved from elsewhere, or a line break.</summary>
internal abstract record Piece;

internal sealed record Insert(string Text) : Piece;

internal sealed record Move(int Start, int End) : Piece;

/// <summary>A line break, indented two past where the anchor ends up.</summary>
internal sealed record NewLine(int Anchor) : Piece;

internal sealed record Edit(int Start, int End, Category Category, IReadOnlyList<Piece> Pieces)
{
    public static Edit Replace(int start, int end, Category category, string text) =>
        new(start, end, category, [new Insert(text)]);
}

internal static class Edits
{
    public static IEnumerable<Edit> InOrder(IEnumerable<Edit> edits) =>
        edits.OrderBy(e => e.Start).ThenBy(e => e.End);

    public static string Apply(string text, IReadOnlyList<Edit> edits)
    {
        var lines = new LineMap(text);
        var result = new StringBuilder();
        var at = 0;
        foreach (var edit in InOrder(edits))
        {
            result.Append(text, at, edit.Start - at);
            foreach (var piece in edit.Pieces)
            {
                switch (piece)
                {
                    case Insert insert:
                        result.Append(insert.Text);
                        break;
                    case Move move:
                        result.Append(text, move.Start, move.End - move.Start);
                        break;
                    case NewLine line:
                        result.Append('\n').Append(' ', lines.At(line.Anchor).Column + 1);
                        break;
                }
            }

            at = edit.End;
        }

        return result.Append(text, at, text.Length - at).ToString();
    }
}
