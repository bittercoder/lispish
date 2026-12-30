using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// A text that may be half written, read a top-level form at a time: a form that does not parse does not stop the others
/// from being read. Everything that helps with a text being typed reads it through this and <see cref="Syntax"/>.
/// </summary>
internal sealed class HalfWritten
{
    private static readonly ConditionalWeakTable<string, HalfWritten> Texts = [];

    private HalfWritten(string readable, IReadOnlyList<Node> broken) => (Readable, Broken) = (readable, broken);

    /// <summary>
    /// The text with what does not parse blanked out, so that it parses, with everything else where it was written.
    /// </summary>
    public string Readable { get; }

    /// <summary>The top-level forms that do not parse, whose shape is all that can be read of them.</summary>
    public IReadOnlyList<Node> Broken { get; }

    public static HalfWritten Of(string text) => Texts.GetValue(text, Read);

    /// <summary>The expressions of a top-level node, or null if it does not parse.</summary>
    public static IReadOnlyList<SExprBase>? Forms(string text, int start, int end)
    {
        try
        {
            // Not stored: an editor asks of every version of a text, which would push real sources out.
            return SourceReading.ReadAll(text[start..end], start: SourceReading.At(text, start)).Forms;
        }
        catch (ParseException)
        {
            return null;
        }
    }

    private static HalfWritten Read(string text)
    {
        if (Parses(text)) return new(text, []);
        var readable = string.Create(text.Length, text, static (chars, written) =>
        {
            for (var i = 0; i < chars.Length; i++) chars[i] = written[i] is '\n' or '\r' ? written[i] : ' ';
        }).ToCharArray();
        var broken = new List<Node>();
        foreach (var node in Syntax.Of(text).Top)
            if (node.Closed && Forms(text, node.Start, node.End) is not null)
                text.CopyTo(node.Start, readable, node.Start, node.End - node.Start);
            else if (node.IsContainer)
                broken.Add(node);
        var blanked = new string(readable);
        return new(Parses(blanked) ? blanked : "", broken);
    }

    private static bool Parses(string text)
    {
        try
        {
            SourceReading.ReadAll(text);
            return true;
        }
        catch (ParseException)
        {
            return false;
        }
    }
}
