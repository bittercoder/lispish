namespace Lispish;

// The forms and the lists of names that code was written with before 0.5.0, which are refused with what to write.
internal static class OldForms
{
    private static readonly Dictionary<string, string> Heads = new(StringComparer.Ordinal)
    {
        ["define"] = "def",
        ["define-async"] = "defn-async",
        ["lambda"] = "fn",
        ["async-lambda"] = "fn-async",
        ["=>"] = "fn"
    };

    /// <summary>Whether a name, with or without lisp/, is one that another has taken the place of.</summary>
    public static bool IsOldHead(string name) => Heads.ContainsKey(Evaluator.Unprefixed(name));

    /// <summary>
    /// Whether what is written here has to use the new forms. Code with no place was built rather than written.
    /// </summary>
    public static bool AreRefused(SourcePosition at) => at.HasLocation && !at.KeepsOldForms;

    private const string OldForm = "Old form", ListForVector = "List where a vector goes";

    /// <summary>Whether an error is one of these.</summary>
    public static bool IsRefusal(EvalException error) => error.Diagnostic.Title is OldForm or ListForVector;

    /// <summary>Refuses a form that starts with one of the old names.</summary>
    public static void RefuseHead(List form)
    {
        if (form is { IsEmpty: false, First: Symbol head } && AreRefused(head.Position)) throw OldHead(form, head);
    }

    private static EvalException OldHead(List form, Symbol head)
    {
        var name = Evaluator.Unprefixed(head.Name);
        var prefix = head.Name[..^name.Length];
        var function = name == "define-async" || name == "define" && !form.Rest.IsEmpty && form.Rest.First is List;
        var written = prefix + (name == "define" && function ? "defn" : Heads[name]);
        var shape = name switch
        {
            "define" or "define-async" when function => $"({written} name [parameter...] body...)",
            "define" => $"({written} name value)",
            _ => $"({written} [parameter...] body...)"
        };
        return new EvalException($"{head.Name}: write {written} instead, as in {shape}", head.Position)
        {
            Explain = _ =>
            {
                var fix = FixFor(form, name, written, function);
                return new Diagnostic(OldForm)
                {
                    Primary = new Label(default, $"this is written {written}"),
                    Hint = fix is null ? $"Write it as {shape}." : "Write it as:",
                    Fixes = fix is null ? [] : [fix]
                };
            }
        };
    }

    // Null unless the form is written where it is said to be, and has the parts to be put in their new places.
    private static Fix? FixFor(List form, string old, string written, bool function)
    {
        var items = form.ToArray();
        if (items.Length < (old == "define" && !function ? 3 : 2)) return null;
        items[0] = new Symbol(written);

        var title = $"Write it with {written}";
        if (function)
        {
            if (items[1] is not List { IsEmpty: false, First: Symbol { Package: null } } signature) return null;
            return FixEdits.Signature(form, written, signature, title);
        }

        if (old != "define")
        {
            var parameters = items[1] switch
            {
                List list => VectorValue.Of(list.ToArray()),
                VectorValue vector => vector,
                Symbol symbol when old == "=>" => VectorValue.Of([symbol]),
                _ => null
            };
            if (parameters is null || items.Length < 3) return null;
            items[1] = parameters;
        }

        return FixEdits.Rewrite(form.Position, form, new List(items), title, Confidence.Certain);
    }

    /// <summary>The error for a list where names are bound.</summary>
    /// <param name="form">What the form that binds them is called, or null where that is not known.</param>
    public static EvalException ListOfNames(List list, string? form)
    {
        // let and using as Scheme writes them, with each name and its value in a list of their own.
        var paired = form is "let" or "lisp/let" or "using" or "lisp/using" && !list.IsEmpty
            && list.All(item => item is List { Count: 2 } pair && pair.First is Symbol { Package: null });
        var items = paired ? list.SelectMany(pair => (List)pair).ToArray() : list.ToArray();
        var vector = VectorValue.Of(items);
        var says = $"{(form is null ? "N" : form + ": n")}ames are bound in a vector, not the list {list.ToSyntax()}";
        return new EvalException(says, list.Position)
        {
            Explain = _ =>
            {
                var fix = FixEdits.Rewrite(list.Position, list, vector, "Write it as a vector", Confidence.Certain);
                // A title of its own, as what reads code cannot tell the names in such a list.
                return new Diagnostic(paired ? $"{form} takes names and values in one vector" : ListForVector)
                {
                    Primary = new Label(default, paired
                        ? "each name and its value are in a list of their own"
                        : "names are bound in a vector, in square brackets"),
                    Hint = fix is null ? $"Write it as {vector.ToSyntax()}." : "Write it as:",
                    Fixes = fix is null ? [] : [fix]
                };
            }
        };
    }
}
