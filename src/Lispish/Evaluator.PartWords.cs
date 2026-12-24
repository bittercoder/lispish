namespace Lispish;

// A special form written with the names of its parts, as they are in its signature: (cast Type System.Int32 value 1).
// The names are taken out, and what is left is only shown if it has the shape the form wants.
public sealed partial class Evaluator
{
    private sealed record Parts(string[] Words, Func<SExprBase[], bool> Fits);

    private static readonly Dictionary<string, Parts> PartsOf = new()
    {
        ["define"] = new(["name", "expr", "parameter", "body"],
            f => f.Length == 3 && f[1] is Symbol || f.Length >= 3 && IsSymbolList(f[1])),
        ["defmacro"] = new(["name", "parameter", "parameters", "body"],
            f => f.Length >= 4 && f[1] is Symbol && f[2] is List),
        ["lambda"] = new(["parameter", "parameters", "body"], f => f.Length >= 3 && IsSymbolList(f[1])),
        ["async-lambda"] = new(["parameter", "parameters", "body"], f => f.Length >= 3 && IsSymbolList(f[1])),
        ["let"] = new(["name", "value", "body"], f => f.Length >= 3 && IsBindings(f[1])),
        ["using"] = new(["name", "value", "body"], f => f.Length >= 3 && IsBindings(f[1])),
        ["cast"] = new(["Type", "type", "value"], f => f.Length == 3),
        ["as"] = new(["Type", "type", "value"], f => f.Length == 3),
        ["typeof"] = new(["Type", "type"], f => f.Length == 2),
        ["new"] = new(["Type", "type"], f => f.Length >= 2 && f[1] is Symbol),
        ["set!"] = new(["place", "value"], f => f.Length == 3),
        ["add!"] = new(["event", "handler"], f => f.Length == 3),
        ["remove!"] = new(["event", "handler"], f => f.Length == 3),
        ["throw"] = new(["exception"], f => f.Length == 2),
        ["do"] = new(["expr", "body"], f => f.Length >= 2),
        ["and"] = new(["expr"], f => f.Length >= 2),
        ["or"] = new(["expr"], f => f.Length >= 2),
        ["defrecord"] = new(["name", "field", "fields"], f => f.Length == 3 && f[1] is Symbol && f[2] is List)
    };

    private static bool IsSymbolList(SExprBase code) => code is List list && list.All(item => item is Symbol);

    private static bool IsBindings(SExprBase code) =>
        code is List list && list.Count % 2 == 0 && list.Where((_, i) => i % 2 == 0).All(item => item is Symbol);

    // An error about the shape of a special form, which says more if the parts were named. Otherwise it says which part
    // is missing or to spare, or underlines the wrong one with the label.
    private static EvalException BadForm(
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
        if (form.IsEmpty || form.First is not Symbol { Package: null } head || !PartsOf.TryGetValue(head.Name, out var parts))
            return null;

        var named = new System.Collections.Generic.List<string>();
        var followed = new System.Collections.Generic.List<string>(); // the symbols that words were taken from before
        var bindings = head.Name is "let" or "using";
        var kept = Without(form, from: 1).Select((item, i) =>
            bindings && i == 1 && item is List list ? new List([.. Without(list, from: 0)]) : item).ToArray();
        if (named.Count == 0 || !parts.Fits(kept)) return null;
        // In a binding list, what follows a part's name is taken for a value, so it too may be what is unbound.
        if (unbound is not null && !parts.Words.Contains(unbound) && !(bindings && followed.Contains(unbound)))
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
                    && parts.Words.Contains(word.Name) && !env.TryLookup(word, out _))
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
