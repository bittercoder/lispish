namespace Lispish;

internal sealed partial class PartGuides
{
    // The guides of the clauses of forms such as try, match, select and receive.
    private static IEnumerable<(string Form, PartGuide Part)> Clauses()
    {
        var after = new CallShape("('after milliseconds body...)", "The body is run if nothing has come in that many milliseconds.");
        const string afterHint = "A last clause that limits the wait, as in (after 1000 :none).";
        const string patternHint = "A pattern and then its result, as in (list :ok x) x. A guard goes between them: n :when (pos? n) n.";

        return
        [
            ("cond", new("result...",
                "What the test before it gives, and then more tests with their results, as in (pos? n) :more :else :none.")),
            ("case", new("result...",
                "What the value before it gives, then more values and results, as in 1 \"one\" (2 3) \"few\". A last form alone is the default.")),
            ("match", new("[pattern result]...", patternHint)),
            ("receive", new("[pattern result]...", patternHint)),
            ("receive", new("[(after milliseconds body...)]", afterHint, after)),
            ("or-else", new("other...", "Another branch, tried where every branch before it calls retry.")),
            ("or-else", new("[(after milliseconds body...)]", afterHint, after)),
            ("select", new("clause...",
                "A clause for each operation, as in ((<! in) x x) or ((>! out 1) sent sent).",
                new CallShape("(test binding body...)", "The body is run if this operation is the one that happens.",
                    new PartGuide("test", "A channel or (<! channel) to take from, or (>! channel value) to put.",
                        new CallShape("('<! channel)", "Takes the next value from the channel."),
                        new CallShape("('>! channel value)", "Puts the value on the channel.")),
                    new PartGuide("binding", "A name for the value taken or put, or [value channel] to name the channel too.",
                        new CallShape("[value channel]", "Names for what was taken or put, and for the channel.")),
                    new PartGuide("body...", "What to do, with the names of the binding.")))),
            ("select", new("[(:default body...)]",
                "A clause that is run if no operation is ready at once, as in (:default nil).",
                new CallShape("(:default body...)", "The body is run if no operation is ready at once."))),
            ("try", new("(catch pattern name [:when test] body...)...",
                "A clause for what was thrown, as in (catch System.Exception e (.Message e)).",
                new CallShape("('catch pattern name [:when test] body...)", "The body is run for an exception that fits the pattern.",
                    new PartGuide("pattern", "An exception type, (Type :Property value...) or (or pattern...).",
                        new CallShape("('or pattern...)", "Fits what any one of the patterns fits.",
                            new PartGuide("pattern...", "An exception type, or (Type :Property value...).")),
                        new CallShape("(Type [:Property value]...)", "Fits the type where each property has its value.",
                            new PartGuide("[:Property value]...", "A property and the value it must have, as in :ParamName \"n\".")))))),
            ("try", new("(finally body...)",
                "A last clause that is run however the body is left.",
                new CallShape("('finally body...)", "The body is run after the rest, whether or not it threw."))),
            ("alts", new("ops",
                "A list or vector of channels to take from and [channel value] pairs to put, as in [in [out 1]].",
                new CallShape("[operation...]", null,
                    new PartGuide("operation...", "A channel to take from, or a [channel value] pair to put.",
                        new CallShape("[channel value]", "Puts the value on the channel."))))),
        ];
    }
}
