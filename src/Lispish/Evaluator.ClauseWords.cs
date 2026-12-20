namespace Lispish;

// The same as for the other special forms, for those made of clauses: the names of parts are taken out of the form and
// out of each clause of it. A part is left as it was if it would not have the shape it needs without them.
public sealed partial class Evaluator
{
    private const int MaxClauses = 200; // characters of a corrected form with clauses that is worth showing

    // One sort of list in such a form: the words that name its parts, the shape it needs, and what its items are.
    private sealed record Clause(string[] Words, Func<SExprBase[], bool> Fits)
    {
        public Func<SExprBase[], int, Clause?> Item { get; init; } = (_, _) => null;
    }

    private static readonly Clause Pair = new(["name", "type", "Type"], f => f.Length == 2 && f[0] is Symbol);

    private static readonly Clause ParameterList = new(["parameter"], _ => true) { Item = (_, _) => Pair };

    private static Func<SExprBase[], int, Clause?> ParametersAt(int at) => (_, i) => i == at ? ParameterList : null;

    private static Func<SExprBase[], bool> ListAt(int at, int least) =>
        f => f.Length >= least && f[at] is List;

    private static readonly Clause Property =
        new(["name", "Name", "type", "Type"], f => f.Length >= 3 && f[1] is Symbol);

    // What is in a class, an interface or a reify, by what it starts with.
    private static Clause? Member(SExprBase[] form)
    {
        string[] words = ["name", "Name", "parameters", "type", "Type", "ReturnType", "body"];
        return form.FirstOrDefault() switch
        {
            KeywordValue { Name: "extends" or "implements" } =>
                new(["base", "interface", "type", "Type", "member"], f => f.Length >= 2) { Item = MemberAt(2) },
            Symbol { Name: "property" or "event" } => Property,
            Symbol { Name: "method" or "static" } => new(words, ListAt(2, 4)) { Item = ParametersAt(2) },
            Symbol => new(words, ListAt(1, 2)) { Item = ParametersAt(1) },
            _ => null
        };
    }

    private static Func<SExprBase[], int, Clause?> MemberAt(int from) =>
        (items, i) => i >= from && items[i] is List member ? Member([.. member]) : null;

    private static Func<SExprBase[], int, Clause?> Each(Clause clause, int from) =>
        (_, i) => i >= from ? clause : null;

    private static readonly Clause CatchWords = new(["pattern", "type", "Type", "name", "body"], f => f.Length >= 3);
    private static readonly Clause FinallyWords = new(["body"], _ => true);

    private static readonly Dictionary<string, Clause> ClausesOf = new()
    {
        ["defclass"] = new(["name", "Name", "option", "member"], f => f.Length >= 2 && f[1] is Symbol)
            { Item = MemberAt(2) },
        ["definterface"] = new(["name", "Name", "member"], f => f.Length >= 2 && f[1] is Symbol) { Item = MemberAt(2) },
        ["reify"] = new(["clause", "member"], _ => true) { Item = MemberAt(1) },
        ["defgeneric"] = new(["name", "parameters", "doc"], f => f.Length is 3 or 4 && f[1] is Symbol && f[2] is List)
            { Item = ParametersAt(2) },
        ["defmethod"] = new(["name", "parameters", "body"], ListAt(2, 4)) { Item = ParametersAt(2) },
        ["defprotocol"] = new(["name"], f => f.Length >= 2 && f[1] is Symbol)
            { Item = Each(new(["function", "name", "parameters"], ListAt(1, 2)) { Item = ParametersAt(1) }, 2) },
        ["extend"] = new(["type", "Type", "protocol"], f => f.Length >= 3)
            { Item = Each(new(["function", "name", "parameters", "body"], ListAt(1, 3)) { Item = ParametersAt(1) }, 3) },
        ["defexception"] = new(["name", "Name", "field", "fields"], f => f.Length is 3 or 5 && f[1] is Symbol),
        ["base"] = new(["method", "object", "argument"], f => f.Length >= 3),
        ["raise-event"] = new(["object", "name", "Name", "argument"], f => f.Length >= 3),
        ["try"] = new(["body"], _ => true)
        {
            Item = (items, i) => items[i] is List { IsEmpty: false, First: Symbol clause }
                ? clause.Name switch { "catch" => CatchWords, "finally" => FinallyWords, _ => null }
                : null
        }
    };

    // Null if no part is named in the form or its clauses.
    private static Diagnostic? ExplainClauseWords(List form, Environment env)
    {
        if (form.IsEmpty || form.First is not Symbol { Package: null } head
            || !ClausesOf.TryGetValue(head.Name, out var shape))
            return null;

        var named = new System.Collections.Generic.List<string>();
        var corrected = Correct(form, shape).ToSyntax();
        if (named.Count == 0) return null;

        return new Diagnostic("Unbound symbol")
        {
            Text = NotWords(named, head.Name),
            ExpectedIntro = "Did you mean:",
            Expected = corrected.Length > MaxClauses ? null : corrected
        };

        List Correct(List list, Clause clause)
        {
            var items = list.ToArray();
            var found = new System.Collections.Generic.List<string>();
            var kept = new System.Collections.Generic.List<SExprBase>();
            for (var i = 0; i < items.Length; i++)
            {
                if (i + 1 < items.Length && items[i] is Symbol { Package: null } word
                    && clause.Words.Contains(word.Name) && !env.TryLookup(word, out _)
                    // (property name System.String) has a property called name, and no word to take out.
                    && !(word.Name is "name" or "Name" && TypeNamedBy(items[i + 1], env) is not null))
                    found.Add(word.Name);
                else
                    kept.Add(items[i]);
            }

            var result = kept.ToArray();
            if (found.Count > 0 && clause.Fits(result)) named.AddRange(found);
            else result = items;

            return new List([.. result.Select((item, i) =>
                item is List inner && clause.Item(result, i) is { } of ? Correct(inner, of) : item)]);
        }
    }

    private static string NotWords(IReadOnlyList<string> named, string form)
    {
        var names = named.Distinct().ToList();
        return $"{Suggest.Join(names)} {(names.Count == 1 ? "is the name of a part" : "are the names of parts")} "
            + $"of {form}, not words to write. The parts are given by position.";
    }

    // Adds what was probably meant to an error from reading a form with clauses.
    private static EvalException WithClauseWords(EvalException error, List form, Environment env)
    {
        if (ExplainClauseWords(form, env) is not { } explained) return error;
        var at = error.Position.IsKnown ? error.Position : form.Position;
        return error.Placed(at, explained with { Title = error.Detail });
    }

    private static T Reading<T>(List form, Environment env, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (EvalException error)
        {
            throw WithClauseWords(error, form, env);
        }
    }

    // parameter, written before each name in a list of parameters, is what makes it appear twice.
    private static EvalException DuplicateParameter(string message, Symbol symbol, List parameters) =>
        new(message, symbol.Position)
        {
            Explain = symbol.Name != "parameter" ? null : _ => new Diagnostic(message)
            {
                Text = NotWords(["parameter"], "a list of parameters"),
                ExpectedIntro = "Did you mean:",
                Expected = new List([.. parameters.Where(p => p is not Symbol { Name: "parameter" })]).ToSyntax()
            }
        };
}
