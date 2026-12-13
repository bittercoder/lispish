using System.Text;

namespace Lispish;

internal sealed partial record Blame
{
    private const int MaxItems = 100;
    private const int MaxNesting = 10;

    /// <summary>
    /// A value as it is shown in an error, cut short if it is very long. A lazy sequence is not read to show it, as
    /// that could go on for ever, or do something: what it has not produced yet is shown as "...".
    /// </summary>
    internal static string Shown(SExprBase value)
    {
        var text = new StringBuilder();
        Write(text, value, 0);
        if (text.Length <= MaxValue) return text.ToString();
        return text.ToString(0, char.IsHighSurrogate(text[MaxValue - 1]) ? MaxValue - 1 : MaxValue) + "…";
    }

    // Writes as ToSyntax does, stopping once there is more than will be shown.
    private static void Write(StringBuilder text, SExprBase value, int nesting)
    {
        if (text.Length > MaxValue) return;
        switch (value)
        {
            case ISequence or RecordValue when nesting >= MaxNesting:
                text.Append("...");
                break;
            case List { Count: 2, First: Symbol { Package: null } head } quoted
                when List.QuotePrefix(head.Name) is { } prefix
                     && !(prefix == "," && quoted[1] is Symbol { Name: ['@', ..] }):
                text.Append(prefix);
                Write(text, quoted[1], nesting + 1);
                break;
            case List or ConsSequence or LazySeq:
                WriteItems(text, (ISequence)value, nesting);
                break;
            // Whether a record is a sequence, and what is in it, is found out by running its methods.
            case RecordValue record when record.IsSequence:
                text.Append("#<").Append(record.Type.Name).Append('>');
                break;
            case RecordValue { Type.Printer: null } record:
                text.Append("#<").Append(record.Type.Name);
                for (var i = 0; i < record.Values.Length; i++)
                {
                    text.Append(" :").Append(record.Type.Fields[i]).Append(' ');
                    Write(text, record.Values[i], nesting + 1);
                }

                text.Append('>');
                break;
            default:
                text.Append(value.ToSyntax());
                break;
        }
    }

    private static void WriteItems(StringBuilder text, ISequence sequence, int nesting)
    {
        text.Append('(');
        for (var count = 0; text.Length <= MaxValue; count++)
        {
            var space = count > 0 ? " " : "";
            if (sequence is LazySeq lazy)
            {
                if (lazy.Produced is not { } produced)
                {
                    text.Append(space).Append("...");
                    break;
                }

                sequence = produced;
                count--;
                continue;
            }

            // Both of these hand over their items without running anything.
            if (!sequence.TryUncons(out var item, out sequence)) break;
            text.Append(space);
            if (count == MaxItems)
            {
                text.Append("...");
                break;
            }

            Write(text, item, nesting + 1);
        }

        text.Append(')');
    }
}
