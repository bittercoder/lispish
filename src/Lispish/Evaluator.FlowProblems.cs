namespace Lispish;

// (%flow-raise message exception places) raises what is wrong with a flow as one diagnostic, with a mark for each
// problem. A place is (form label hint written meant): the code the problem is in, or nil where there is none to
// show, what to write under it, what to do, and for a misspelt name what is written and what was meant. With nothing
// written, meant is a function to wrap the form in.
public sealed partial class Evaluator
{
    private static Fix? Wrapped(SourcePosition at, string function) =>
        SourceStore.Find(at) is { } source && Fix.OffsetOf(source.Text, at) is { } start
            && Parser.EndOfExpression(source.Text, start) is { } end
                ? Fix.Replace(at, $"({function} {source.Text[start..end]})", $"Wrap it in ({function} ...)")
                : null;

    private static IEnumerable<SExprBase> Items(SExprBase seq)
    {
        for (var rest = seq as ISequence; rest is not null && rest.TryUncons(out var first, out var next); rest = next)
            yield return first;
    }

    private void DefineFlowProblems() =>
        DefineBuiltin("%flow-raise", args =>
        {
            var (message, exception, places) = ((StringValue)args[0], args[1], args[2]);

            var marks = Items(places).Select(place =>
            {
                var parts = Items(place).ToList();
                return (At: parts[0] is NilValue ? default : parts[0].Position, Label: ((StringValue)parts[1]).Value,
                    Hint: (parts[2] as StringValue)?.Value, Written: (parts[3] as StringValue)?.Value,
                    Meant: (parts[4] as StringValue)?.Value);
            }).OrderBy(mark => !mark.At.IsKnown).ToList();

            var first = marks[0];
            // The corrected code goes under the hint that introduces it, which is said last.
            var cause = (exception as DotNetObject)?.Value as Exception;
            throw new EvalException(message.Value, first.At, cause)
            {
                InExpansion = true,
                Explain = _ => new Diagnostic("Invalid flow")
                {
                    Primary = new Label(default, first.Label),
                    Secondary = marks.Skip(1).Where(m => m.At.IsKnown).Select(m => new Label(m.At, m.Label)).ToList(),
                    // What has nowhere to be marked is said below.
                    Text = marks.Skip(1).Any(m => !m.At.IsKnown)
                        ? string.Join('\n', marks.Skip(1).Where(m => !m.At.IsKnown).Select(m => m.Label))
                        : null,
                    Hint = marks.Select(m => m.Hint).OfType<string>().Distinct().OrderBy(h => h == "Did you mean:").ToList() is { Count: > 0 } hints
                        ? string.Join('\n', hints)
                        : null,
                    Fixes = marks.Where(m => m.At.IsKnown && m.Meant is not null)
                        .Select(m => m.Written is null
                            ? Wrapped(m.At, m.Meant!)
                            : FixEdits.Rename(m.At, m.Written, m.Meant!, Confidence.Likely))
                        .OfType<Fix>().ToList()
                }
            };
        });
}
