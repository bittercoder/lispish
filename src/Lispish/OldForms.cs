using System.Runtime.CompilerServices;

namespace Lispish;

// The forms and the lists of names that code was written with before 0.6.0, which are refused with what to write.
internal static class OldForms
{
    private static readonly Dictionary<string, string> Heads = new(StringComparer.Ordinal)
    {
        ["define"] = "def",
        ["define-async"] = "defn-async",
        ["lambda"] = "fn",
        ["async-lambda"] = "fn-async",
        ["=>"] = "fn",
        ["strict"] = "language"
    };

    /// <summary>Whether a name, with or without lisp/, is one that another has taken the place of.</summary>
    public static bool IsOldHead(string name) => Heads.ContainsKey(Evaluator.Unprefixed(name));

    /// <summary>What to write instead of a name, with or without lisp/; null if it is not an old one.</summary>
    public static Retirement? RetirementOf(string name)
    {
        var old = Evaluator.Unprefixed(name);
        if (!Heads.TryGetValue(old, out var replacement)) return null;
        var use = old switch
        {
            "define" => "`def` to bind a value, or `defn` to define a function",
            "strict" => "`(language :types :strict)` instead",
            _ => $"`{replacement}` instead"
        };
        return new("obsolete", $"This is the old form. Use {use}.");
    }

    /// <summary>
    /// Whether what is written here has to use the new forms. Code with no place was built rather than written.
    /// </summary>
    public static bool AreRefused(SourcePosition at) => at.HasLocation;

    /// <summary>Refuses a form that starts with one of the old names.</summary>
    /// <param name="context">Where the form is written, which says what the program has by the new names.</param>
    public static void RefuseHead(List form, EvalContext context)
    {
        if (form is { IsEmpty: false, First: Symbol head } && AreRefused(head.Position)) throw OldHead(form, head, context);
    }

    private static EvalException OldHead(List form, Symbol head, EvalContext context)
    {
        var name = Evaluator.Unprefixed(head.Name);
        var prefix = head.Name[..^name.Length];
        var function = name == "define-async" || name == "define" && !form.Rest.IsEmpty && form.Rest.First is List;
        var replacement = name == "define" && function ? "defn" : Heads[name];
        // lisp/ is the built-in one, whatever else has the name.
        if (prefix.Length == 0 && (context.Hides(replacement) || NamedInText(head.Position, replacement))) prefix = "lisp/";
        var written = prefix + replacement;
        var shape = name switch
        {
            "strict" => $"({written} :types :strict)",
            "define" or "define-async" when function => $"({written} name [parameter...] body...)",
            "define" => $"({written} name value)",
            _ => $"({written} [parameter...] body...)"
        };
        return new EvalException($"{head.Name}: write {written} instead, as in {shape}", head.Position)
        {
            OldFormRefusal = true,
            IsOldForm = true,
            Explain = _ =>
            {
                var fix = FixFor(form, name, written, function);
                return new Diagnostic("Old form")
                {
                    Primary = new Label(default, $"this is written {(name == "strict" ? shape : written)}"),
                    Hint = fix is null ? $"Write it as {shape}." : "Write it as:",
                    Fixes = fix is null ? [] : [fix]
                };
            }
        };
    }

    // The names that each text has other than as what is called, so is read once for all its refusals.
    private static readonly ConditionalWeakTable<SourceText, HashSet<string>> Named = [];

    // Whether the text that code was read from may bind a name, which a check that runs nothing cannot otherwise tell
    // of a parameter or a local.
    private static bool NamedInText(SourcePosition at, string name) =>
        SourceStore.TextFrom(at) is var (source, _) && Named.GetValue(source, NamesIn).Contains(name);

    private static HashSet<string> NamesIn(SourceText source)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var form in SourceReading.ReadAll(source.Text)) Add(form);
        }
        catch (ParseException)
        {
            // What does not read is not offered a fix either.
        }

        return names;

        void Add(SExprBase code)
        {
            switch (code)
            {
                case Symbol symbol: names.Add(symbol.Name); break;
                case List { IsEmpty: false } list:
                    // A head alone is a list of one name, as in (lambda (fn) ...).
                    foreach (var item in list.First is Symbol && !list.Rest.IsEmpty ? list.Rest : list) Add(item);
                    break;
                case VectorValue vector: foreach (var item in vector.Items) Add(item); break;
                case MapValue map: foreach (var (key, value) in map.Items) { Add(key); Add(value); } break;
                case SetValue set: foreach (var item in set.Items) Add(item); break;
            }
        }
    }

    // Null unless the form is written where it is said to be, and has the parts to be put in their new places.
    private static Fix? FixFor(List form, string old, string written, bool function)
    {
        var items = form.ToArray();
        if (old == "strict")
            return items.Length == 1
                ? FixEdits.Rewrite(form.Position, form,
                    new List([new Symbol(written), new KeywordValue("types"), new KeywordValue("strict")]),
                    "Write it with language", Confidence.Certain)
                : null;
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

    /// <summary>
    /// Refuses <c>(:attributes ...)</c>, which <c>(:meta ...)</c> replaced in 0.8.0, where a member of a type is written.
    /// </summary>
    public static void RefuseAttributesMember(SExprBase member, string what)
    {
        if (member is List { IsEmpty: false, First: KeywordValue { Name: "attributes" } } clause)
            throw OldAttributes(clause, what);
    }

    /// <summary>
    /// The same where a body may start, when only a list of attributes is one, as <c>(:attributes m)</c> reads a key of
    /// a map. What ends a body that has to be there is its value, so is code.
    /// </summary>
    public static void RefuseAttributes(List rest, string what, bool optionalBody = false)
    {
        if (!rest.IsEmpty && (optionalBody || !rest.Rest.IsEmpty) && IsAttributesClause(rest.First))
            throw OldAttributes((List)rest.First, what);
    }

    /// <summary>The same for the clause written after a parameter's name or type.</summary>
    public static void RefuseParameterAttributes(SExprBase parameter, string what)
    {
        if (parameter is List { Count: >= 2 } list && IsAttributesClause(list[list.Count - 1]))
            throw OldAttributes((List)list[list.Count - 1], what);
    }

    private static bool IsAttributesClause(SExprBase form) =>
        form is List { Count: >= 2, First: KeywordValue { Name: "attributes" } } list && list.Rest.All(IsAttribute);

    // (Type argument...), whose type is capitalised, unlike a call of a function or a method.
    private static bool IsAttribute(SExprBase item) =>
        item is List { IsEmpty: false, First: Symbol type }
        && type.Name[(type.Name.LastIndexOf('.') + 1)..] is [var first, ..] && char.IsUpper(first)
        && !type.Name.StartsWith('.');

    private static EvalException OldAttributes(List clause, string what)
    {
        var corrected = new List([new KeywordValue("meta"), .. clause.Rest]);
        var shown = corrected.ToSyntax();
        return new EvalException($"{what}: write (:meta ...) instead of (:attributes ...), as in {shown}", clause.Position)
        {
            OldFormRefusal = true,
            IsOldForm = true,
            Explain = _ =>
            {
                var fix = FixEdits.Rewrite(clause.Position, clause, corrected, "Write it with :meta", Confidence.Certain);
                return new Diagnostic("Old form")
                {
                    Primary = new Label(default, ".NET attributes are written in (:meta ...)"),
                    Hint = fix is null ? $"Write it as {shown}." : "Write it as:",
                    Fixes = fix is null ? [] : [fix]
                };
            }
        };
    }

    /// <summary>Whether each item is a name and its value in a list of their own, as in ((x 1) (y 2)).</summary>
    public static bool ArePairs(List list) =>
        !list.IsEmpty && list.All(item => item is List { Count: 2 } pair && pair.First is Symbol { Package: null });

    private static SExprBase Vectorised(SExprBase pattern) =>
        BindingList.Items(pattern) is { } items ? VectorValue.Of(items.Select(Vectorised)) : pattern;

    /// <summary>The error for a list where names are bound.</summary>
    /// <param name="form">What the form that binds them is called, or null where that is not known.</param>
    public static EvalException ListOfNames(List list, string? form)
    {
        // let and using as Scheme writes them, with each name and its value in a list of their own.
        var paired = form is "let" or "lisp/let" or "using" or "lisp/using" && ArePairs(list);
        var items = paired ? list.SelectMany(pair => (List)pair).ToArray() : list.ToArray();
        // Every list of a macro's parameters takes an argument apart, however deep, so all are written again.
        var vector = VectorValue.Of(form == "defmacro" ? items.Select(Vectorised) : items);
        var says = $"{(form is null ? "N" : form + ": n")}ames are bound in a vector, not the list {list.ToSyntax()}";
        return new EvalException(says, list.Position)
        {
            // Not for pairs, as what reads code cannot tell the names in such a list.
            OldFormRefusal = !paired,
            IsOldForm = true,
            Explain = _ =>
            {
                var fix = FixEdits.Rewrite(list.Position, list, vector, "Write it as a vector", Confidence.Certain);
                return new Diagnostic(paired ? $"{form} takes names and values in one vector" : "List where a vector goes")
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
