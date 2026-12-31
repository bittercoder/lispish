namespace Lispish;

internal sealed partial class PartGuides
{
    // The guides of the vectors that bind names.
    private static IEnumerable<(string Form, PartGuide Part)> Bindings()
    {
        const string pattern = "A name, or a vector or map pattern that takes the value apart.";
        var inTurn = new CallShape("[name value ...]", null,
            new PartGuide("name", pattern),
            new PartGuide("value", "An expression, which sees the names bound before it."));
        var one = new CallShape("[name value]", null,
            new PartGuide("name", pattern),
            new PartGuide("value", "An expression; the name is bound only if it is not nil."));
        const string levels = "[name collection [:when test] [:while test] [:let [name value...]]...]";
        var each = new CallShape("[name collection [:when test] [:while test] [:let [name value...]] ...]",
            "Names and collections in turn nest, and :when, :while and :let may follow each.",
            new PartGuide("name", pattern),
            new PartGuide("collection", "What to go through, such as a list, a vector, a map or a string."),
            new PartGuide("[:let [name value...]]", "Binds more names for each item, as in :let [y (* x x)].", inTurn));

        return
        [
            ("let", new("[name value...]",
                "A vector of names and values in turn, as in [x 1 y (+ x 1)].", inTurn)),
            ("loop", new("[name value...]",
                "The names that recur gives new values, with where each starts, as in [i 0 total 0].", inTurn)),
            ("$", new("[binding...]",
                "Vectors of names and values for the template, as in [name \"sam\"].", inTurn)),
            ("using", new("[name value...]",
                "Names and what to dispose of, as in [reader (new System.IO.StringReader \"a\")].",
                new CallShape("[name value ...]", null,
                    new PartGuide("name", "A plain name; patterns cannot be used here."),
                    new PartGuide("value", "Something disposable or nil, disposed of when the body is left.")))),
            ("if-let", new("[name value]", "A name and the value to test, as in [x (first items)].", one)),
            ("when-let", new("[name value]", "A name and the value to test, as in [x (first items)].", one)),
            ("for", new(levels, "A name and what to go through, as in [x items :when (pos? x)].", each)),
            ("doseq", new(levels, "A name and what to go through, as in [x items :when (pos? x)].", each)),
            ("doseq-chan", new("[x ch]", "A name and the channel to take from, as in [x in].",
                new CallShape("[x ch]", null,
                    new PartGuide("x", "A plain name, bound to each value taken."),
                    new PartGuide("ch", "The channel, which is read until it is closed.")))),
            ("dotimes", new("[i n [result...]]", "A counter and how many times, as in [i 10].",
                new CallShape("[i n result...]", null,
                    new PartGuide("i", "A name, which counts up from 0."),
                    new PartGuide("n", "An integer, the number of times to go round."),
                    new PartGuide("result...", "Optional forms evaluated at the end, giving what dotimes gives.")))),
        ];
    }
}
