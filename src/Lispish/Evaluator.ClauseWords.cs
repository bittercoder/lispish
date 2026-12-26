namespace Lispish;

// The same as for the other special forms, for those made of clauses: the names of parts are taken out of the form and
// out of each clause of it. A part is left as it was if it would not have the shape it needs without them.
public sealed partial class Evaluator
{
    private const int MaxClauses = 200; // characters of a corrected form with clauses that is worth showing

    // One sort of list in such a form: the words that name its parts, the shape it needs, and what its items are.
    private sealed record Clause(string[] Words, Func<SExprBase[], bool> Fits)
    {
        // Whether the item after the first is a name, which a type or get, set or init may follow.
        public bool Declares { get; init; }

        public Func<SExprBase[], int, Clause?> Item { get; init; } = (_, _) => null;
    }

    private static readonly Clause Pair = new(["name", "type", "Type"], f => f.Length == 2 && f[0] is Symbol);

    private static readonly Clause ParameterList = new(["parameter"], _ => true) { Item = (_, _) => Pair };

    private static Func<SExprBase[], int, Clause?> ParametersAt(int at) => (_, i) => i == at ? ParameterList : null;

    private static Func<SExprBase[], bool> ListAt(int at, int least) =>
        f => f.Length >= least && BindingList.Items(f[at]) is not null;

    private static readonly Clause Property =
        new(["name", "Name", "type", "Type"], f => f.Length >= 3 && f[1] is Symbol) { Declares = true };

    // What is in a class, an interface or a reify, by what it starts with.
    private static Clause? Member(SExprBase[] form)
    {
        string[] words = ["name", "Name", "parameters", "type", "Type", "ReturnType", "body"];
        return form.FirstOrDefault() switch
        {
            KeywordValue { Name: "extends" or "implements" } =>
                new(["base", "interface", "type", "Type", "member"], f => f.Length >= 2) { Item = MemberAt(2) },
            Symbol { Name: "property" or "event" or "field" } => Property,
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
        ["defgeneric"] = new(["name", "parameters", "doc"], f => f.Length is 3 or 4 && f[1] is Symbol && BindingList.Items(f[2]) is not null)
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
    private static Diagnostic? ExplainClauseWords(
        List form, SourcePosition at, Environment env, string? unbound = null)
    {
        if (form.IsEmpty || form.First is not Symbol { Package: null } head
            || !ClausesOf.TryGetValue(head.Name, out var shape))
            return null;

        var named = new System.Collections.Generic.List<string>();
        var corrected = Correct(form, shape);
        // An unbound symbol is only explained by this if it is one of the words.
        if (named.Count == 0 || unbound is not null && !named.Contains(unbound)) return null;

        return Corrected(new Diagnostic("Unbound symbol") { Text = NotWords(named, head.Name) }, at, form, corrected,
            Confidence.Likely, $"Take out {Suggest.Join(named.Distinct().ToList())}");

        List Correct(List list, Clause clause)
        {
            var items = list.ToArray();
            var found = new System.Collections.Generic.List<string>();
            var kept = new System.Collections.Generic.List<SExprBase>();
            for (var i = 0; i < items.Length; i++)
            {
                if (items[i] is Symbol { Package: null } word && IsLabel(word.Name, items, i, clause, env))
                    found.Add(word.Name);
                else
                    kept.Add(items[i]);
            }

            var result = kept.ToArray();
            if (found.Count > 0 && clause.Fits(result)) named.AddRange(found);
            else result = items;

            return new List([.. result.Select((item, i) =>
                BindingList.Items(item) is { } inner && clause.Item(result, i) is { } of
                    ? WrittenAs(item, Correct(inner, of))
                    : item)]);
        }
    }

    // A corrected list, in the brackets that it was written in.
    private static SExprBase WrittenAs(SExprBase original, List corrected) =>
        original is VectorValue ? VectorValue.Of(corrected) : corrected;

    // Whether a word is there to say what follows it, rather than being a name that was meant.
    private static bool IsLabel(string word, SExprBase[] items, int at, Clause clause, Environment env)
    {
        if (at + 1 >= items.Length || !clause.Words.Contains(word)) return false;

        var next = items[at + 1];
        if (env.TryLookup(word, out _)) return false;
        // What a list starts with is what it is, unless a name comes after: (function go (self)).
        if (at == 0 && next is not Symbol) return false;
        // A name is written before a name: (method name Go ...), not (catch Exception name (str name)).
        if (word is "name" or "Name" && next is not Symbol) return false;
        // (property type System.String get) declares a property called type.
        if (clause.Declares && at == 1
            && (TypeNamedBy(next, env) is not null || next is Symbol { Name: "get" or "set" or "init" }))
            return false;
        // One parameter may be called parameter; it is writing it before each that gives it away.
        return word != "parameter" || items.Count(item => item is Symbol { Name: "parameter" }) > 1;
    }

    private static string NotWords(IReadOnlyList<string> named, string form)
    {
        var names = named.Distinct().ToList();
        return $"{Suggest.Join(names)} {(names.Count == 1 ? "is the name of a part" : "are the names of parts")} "
            + $"of {form}, not words to write. The parts are given by position.";
    }

    // Adds what was probably meant to an error about how a form with clauses is written. Errors from running code
    // that is in it keep what they have to say. It is worked out only when the error is shown.
    internal static EvalException WithClauseWords(EvalException error, List form, Environment env)
    {
        if (!IsAboutWriting(error.Detail, ((Symbol)form.First).Name)) return error;
        var at = error.Position.IsKnown ? error.Position : form.Position;
        return error.Explaining(at, _ => ExplainClauseWords(form, form.Position, env) is { } explained
            ? explained with { Title = error.Detail }
            : error.Diagnostic);
    }

    private static bool IsAboutWriting(string message, string form) =>
        message.StartsWith(form + ":", StringComparison.Ordinal)
        || message.StartsWith(form + " expects", StringComparison.Ordinal)
        || form == "try" && (message.StartsWith("catch ", StringComparison.Ordinal)
            || message.StartsWith("Only catch", StringComparison.Ordinal)
            || message is "Unknown .NET type: type" or "Unknown .NET type: Type" or "Unknown .NET type: pattern");

    internal static T Reading<T>(List form, Environment env, Func<List, Environment, T> read)
    {
        try
        {
            return read(form, env);
        }
        catch (EvalException error)
        {
            var explained = WithClauseWords(error, form, env);
            if (explained == error) throw;
            throw explained;
        }
    }

    // parameter, written before each name in a list of parameters, is what makes it appear twice.
    internal static EvalException DuplicateParameter(string message, Symbol symbol, List parameters) =>
        new(message, symbol.Position)
        {
            Explain = symbol.Name != "parameter" ? null : _ =>
            {
                var diagnostic = new Diagnostic(message) { Text = NotWords(["parameter"], "a vector of parameters") };
                // The list as it is written, which for (define (name a b) ...) has the name in it too.
                if (EnclosingForms(symbol.Position) is not [var written, ..]) return diagnostic;
                var at = symbol.Position.Moved(written.Position.Line, written.Position.Column);
                var kept = new List([.. written.Where(p => p is not Symbol { Name: "parameter" })]);
                var isVector = SourceStore.TextFrom(at) is var (source, start) && source.Text[start] == '[';
                return Corrected(diagnostic, at, AsWritten(written), AsWritten(kept), Confidence.Likely,
                    "Take out parameter");

                SExprBase AsWritten(List list) => isVector ? VectorValue.Of(list) : list;
            }
        };
}
