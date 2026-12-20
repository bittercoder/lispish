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

    // then or else, written as if it said what follows it. It may be the name of a variable, which is fine.
    private static bool IsPartName(SExprBase code, Environment env) =>
        code is Symbol { Package: null, Name: "then" or "else" } name && !env.TryLookup(name, out _);

    private static EvalException BadIf(List list, Environment env)
    {
        const string message = "if expects (if test then) or (if test then else)";
        var named = list.Rest.OfType<Symbol>()
            .Where(s => s is { Package: null, Name: "test" or "then" or "else" } && !env.TryLookup(s, out _))
            .ToList();
        if (!named.Any(s => s.Name != "test")) return new EvalException(message, list.Position);

        return new EvalException(message, list.Position)
        {
            Explain = _ =>
            {
                var names = named.Select(s => s.Name).Distinct().ToList();
                var kept = list.Where(item => !named.Any(n => ReferenceEquals(n, item))).ToList();
                var corrected = kept.Count is 3 or 4 ? new List([.. kept.Select(Unwrapped)]).ToSyntax() : null;
                var are = names.Count == 1 ? "is the name of a part" : "are the names of parts";
                return new Diagnostic(message)
                {
                    Text = $"{Suggest.Join(names)} {are} of if, not words to write. "
                        + "The parts are given by position.",
                    ExpectedIntro = "Did you mean:",
                    Expected = corrected,
                    Hint = corrected is not null && kept.Any(item => Unwrapped(item) != item)
                        ? "Parentheses mean a call, so a value such as 5 is written without them."
                        : null
                };
            }
        };
    }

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
