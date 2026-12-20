namespace Lispish;

// Working out what was probably meant by code that failed, to show it written correctly. All of this is done only when
// an error is shown.
public sealed partial class Evaluator
{
    private const int MaxCorrection = 80; // characters of a corrected form that is worth showing

    // A value that is written as itself.
    private static bool IsValue(SExprBase code) => code
        is IntValue or BigIntValue or ByteValue or RatioValue or DecimalValue or FloatValue or DoubleValue
        or StringValue or CharacterValue or BooleanValue or NilValue;

    // (5), which was most likely meant as 5.
    private static SExprBase Unwrapped(SExprBase code) =>
        code is List { Count: 1 } list && IsValue(list.First) ? list.First : code;

    // The lists, as they are in the source, around what is at a position, the innermost first. The first has it as one
    // of its items. There are none if the source is not kept.
    private static System.Collections.Generic.List<List> EnclosingForms(SourcePosition at)
    {
        var found = new System.Collections.Generic.List<List>();
        if (!at.IsKnown || SourceStore.Find(at) is not { } source) return found;

        try
        {
            foreach (var expression in Parser.ParseAll(source.Text))
                if (Holds(expression)) break;
        }
        catch (ParseException)
        {
            // What does not parse has no forms to show.
        }

        return found;

        bool Holds(SExprBase code)
        {
            if (code is not List list) return false;
            foreach (var item in list)
            {
                if ((item.Position.Line != at.Line || item.Position.Column != at.Column) && !Holds(item)) continue;
                found.Add(list);
                return true;
            }

            return false;
        }
    }
}
