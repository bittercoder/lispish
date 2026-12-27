namespace Lispish;

// A special form written with the names of its parts, as they are in its signature: (cast Type System.Int32 value 1).
// The names are taken out, and what is left is only shown if it has the shape the form wants.
public sealed partial class Evaluator
{
    internal static bool IsSymbolList(SExprBase code) => BindingList.Items(code) is { } list && list.All(item => item is Symbol || Destructuring.IsPattern(item));

    internal static bool IsBindings(SExprBase code) =>
        BindingList.Items(code) is { } list && list.Count % 2 == 0 && list.Where((_, i) => i % 2 == 0).All(item => item is Symbol || Destructuring.IsPattern(item));

    // An error about the shape of a special form, which says more if the parts were named. Otherwise it says which part
    // is missing or to spare, or underlines the wrong one with the label.
    internal static EvalException BadForm(
        string message, List form, Environment env, SExprBase? wrong = null, string? label = null) =>
        new(message, form.Position)
        {
            Explain = at => ExplainPartWords(form, at, env) is { } explained
                ? explained with { Title = message }
                : ExplainShape(form, at, wrong, label)
        };

    // Null if no part is named, or taking the names out does not give a form that would do.
    private static Diagnostic? ExplainPartWords(List form, SourcePosition at, Environment env, string? unbound = null)
    {
        if (form.IsEmpty || form.First is not Symbol { Package: null } head
            || SpecialFormOf(head.Name) is not { WrittenParts: { } words } descriptor)
            return null;

        var named = new System.Collections.Generic.List<string>();
        var followed = new System.Collections.Generic.List<string>(); // the symbols that words were taken from before
        var bindings = Unprefixed(head.Name) is "let" or "using";
        var kept = Without(form, from: 1).Select((item, i) =>
            bindings && i == 1 && BindingList.Items(item) is { } list
                ? WrittenAs(item, new List([.. Without(list, from: 0)]))
                : item).ToArray();
        // The form has to be left with parts it takes, and of the kinds it takes.
        if (named.Count == 0 || !(descriptor.Fits?.Invoke(kept) ?? descriptor.Takes(kept.Length - 1))) return null;
        // In a binding list, what follows a part's name is taken for a value, so it too may be what is unbound.
        if (unbound is not null && !words.Contains(unbound) && !(bindings && followed.Contains(unbound)))
            return null;

        var names = named.Distinct().ToList();
        var diagnostic = new Diagnostic("Unbound symbol")
        {
            Text = $"{Suggest.Join(names)} {(names.Count == 1 ? "is the name of a part" : "are the names of parts")} "
                + $"of {head.Name}, not words to write. The parts are given by position."
        };
        return Corrected(diagnostic, at, form, new List([.. kept]), Confidence.Likely, $"Take out {Suggest.Join(names)}");

        // A name is one that means nothing here, with something after it that it would be the name of.
        System.Collections.Generic.List<SExprBase> Without(List list, int from)
        {
            var items = list.ToArray();
            var left = new System.Collections.Generic.List<SExprBase>();
            for (var i = 0; i < items.Length; i++)
            {
                if (i >= from && i + 1 < items.Length && items[i] is Symbol { Package: null } word
                    && words.Contains(word.Name) && !env.TryLookup(word, out _))
                {
                    named.Add(word.Name);
                    if (items[i + 1] is Symbol next) followed.Add(next.Name);
                }
                else
                    left.Add(Unwrapped(items[i]));
            }

            return left;
        }
    }
}
