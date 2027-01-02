using System.Collections.Immutable;

namespace Lispish;

// Column expressions (see Frames/FrameExpression.cs). The macros of lib/frames.lsp turn what was written into code that
// makes the expression, when they are expanded, and the verbs work it out.
//
// What a part of an expression means is decided by what it reads. One that reads no column is the program's own code,
// kept as it was written, so every name in it means what it says there. Where it does read one, only the special forms
// and col, lit and desc are read as syntax; a macro is expanded and read again; and anything else is a call, whose
// function is the value its name has where it was written. Nothing here depends on what that name is, so a program's own
// function of a core name is what gets called.
public sealed partial class Evaluator
{
    // ---- making the code, at expansion time

    private static BuiltinFunction Maker(string name, Func<IReadOnlyList<SExprBase>, FrameExpression> make) =>
        new("%" + name, (args, _) => make(args));

    private static readonly BuiltinFunction ColumnMaker = Maker("column",
        a => new ColumnExpression(((StringValue)a[0]).Value, a[1]));
    private static readonly BuiltinFunction NamedColumnMaker = Maker("col", a => new ColumnExpression(a[0] switch
    {
        KeywordValue keyword => keyword.Name,
        StringValue text => text.Value,
        _ => throw Wrong($"col: a column name is a keyword or a string, but was given {Blame.Shown(a[0])}",
            a[1].Position, "Expected a column name", $"this is {Blame.Describe(a[0])}",
            "Name a column, such as (col \"Unit Price\").")
    }, a[1]));
    private static readonly BuiltinFunction ConstantMaker = Maker("constant", a => new ConstantExpression(a[0], false, a[1]));
    private static readonly BuiltinFunction DelayedMaker = Maker("delayed", a => new ConstantExpression(a[0], true, a[1]));
    private static readonly BuiltinFunction LocalMaker = Maker("local", a => new LocalExpression(((StringValue)a[0]).Value));
    private static readonly BuiltinFunction CallMaker = Maker("call",
        a => new CallExpression(a[0], false, Expressions(a, 2), a[1]));
    private static readonly BuiltinFunction MemberMaker = Maker("member",
        a => new CallExpression(a[0], true, Expressions(a, 2), a[1]));
    private static readonly BuiltinFunction IfMaker = Maker("if",
        a => new IfExpression((FrameExpression)a[0], (FrameExpression)a[1], (FrameExpression)a[2]));
    private static readonly BuiltinFunction AndMaker = Maker("and", a => new LogicalExpression(false, Expressions(a, 0)));
    private static readonly BuiltinFunction OrMaker = Maker("or", a => new LogicalExpression(true, Expressions(a, 0)));
    private static readonly BuiltinFunction LetMaker = Maker("let",
        a => new LetExpression(((StringValue)a[0]).Value, (FrameExpression)a[1], (FrameExpression)a[2]));
    private static readonly BuiltinFunction DescendingMaker = Maker("desc", a => new DescendingExpression((FrameExpression)a[0]));
    private static readonly BuiltinFunction SummaryMaker = Maker("summary", a => new SummaryExpression(
        Enum.Parse<FrameSummaryKind>(((StringValue)a[0]).Value), a.Count > 2 ? (FrameExpression)a[2] : null, a[1]));

    private void DefineFrameExpressions()
    {
        DefineBuiltin("%frame-expression", args => Compiled(args[0]),
            signature: ["x"], doc: "The code that makes a column expression, for the macros of lispish.frames.");
        DefineBuiltin("%frame-named-expressions", args =>
        {
            var pairs = ItemsOf(args[0]);
            if (pairs.Count == 0)
                throw Wrong("f/with takes a frame, then a name and an expression in pairs", default,
                    "Missing columns", "no columns to make",
                    "Give a name and an expression, such as :total (* :units :price).");
            if (pairs.Count % 2 != 0)
                throw Wrong($"f/with takes a name and an expression in pairs, but {pairs[^1].ToSyntax()} has no expression",
                    pairs[^1].Position, "Name without an expression", "no expression follows this name",
                    $"Put an expression after it, such as {pairs[^1].ToSyntax()} (* :units 2).");
            return new List([.. pairs.Select((item, i) => i % 2 == 0 ? item : Compiled(item))]);
        }, signature: ["pairs"], doc: "The names and expressions of f/with, each expression made into code.");
        DefineBuiltin("%frame-sort-keys", args =>
        {
            var keys = ItemsOf(args[0]);
            if (keys.Count == 0)
                throw Wrong("f/sort-by takes a frame, then what to sort by", default, "Missing sort key",
                    "nothing to sort by", "Name a column, such as :units, or (desc :units) for largest first.");
            return new List([.. keys.Select(SortKey)]);
        }, signature: ["keys"], doc: "The keys of f/sort-by, each made into code.");
    }

    private static ImmutableArray<FrameExpression> Expressions(IReadOnlyList<SExprBase> args, int from) =>
        [.. args.Skip(from).Cast<FrameExpression>()];

    // In a summary, count, first and last of a column are of the group, and elsewhere they are of each row's value.
    private SExprBase Compiled(SExprBase written, bool summary = false) =>
        Compile(written, _expandingIn ?? _global, ImmutableHashSet<string>.Empty, summary);

    private SExprBase SortKey(SExprBase written)
    {
        if (written is not List { IsEmpty: false } descending || ReadAs(descending.First, _expandingIn ?? _global) != "desc")
            return Compiled(written);
        if (descending.Count != 2)
            throw Wrong($"desc takes one key, but was given {descending.Count - 1}", written.Position,
                "Wrong number of arguments", descending.Count == 1 ? "desc is given nothing" : "desc takes only one",
                "Write (desc :units), and give each key of f/sort-by its own desc.");
        return Make(DescendingMaker, Compiled(descending[1]));
    }

    private static List Make(BuiltinFunction maker, params SExprBase[] args) => new([maker, .. args]);

    private static List AsQuoted(SExprBase value) => new(new Symbol("quote"), value);

    private SExprBase Compile(SExprBase code, Environment env, ImmutableHashSet<string> locals, bool summary)
    {
        EnsureStack(code.Position);
        if (!ReadsRow(code, env, locals)) return Constant(code, env);

        switch (code)
        {
            case KeywordValue keyword:
                return Make(ColumnMaker, new StringValue(keyword.Name), keyword);
            case Symbol symbol:
                return Make(LocalMaker, new StringValue(symbol.Name));
            case not List:
                return Opaque(code, env, locals);
        }

        var list = (List)code;
        if (TryExpandOnce(list, env, out var expansion) && !IsColumnSyntax(list, env, locals))
        {
            using (NestColumnExpansion(list)) return Compile(expansion, env, locals, summary);
        }

        if (SummaryOf(list, env, locals, summary) is { } kind) return CompileSummary(kind, list, env, locals);

        SExprBase Inner(SExprBase item) => Compile(item, env, locals, summary);
        EvalException Bad(string message, string title, string label, string hint) =>
            Wrong(message, list.Position, title, label, hint);

        var head = list.First as Symbol;
        switch (ReadAs(list.First, env, locals))
        {
            case "col":
                if (list.Count != 2 || ReadsRow(list[1], env, locals))
                    throw Bad("col takes the name of one column, as (col \"Unit Price\")", "Bad column name",
                        "col takes one name", "Write (col \"Unit Price\"), with the name written out or held in a variable.");
                return Make(NamedColumnMaker, list[1], AsQuoted(list[1]));
            case "desc":
                throw Bad("desc says which way to sort, so it goes around a whole key of f/sort-by", "Misplaced desc",
                    "desc is not a value here", "Put it around the whole key, such as (f/sort-by t (desc :units)).");
            case "if":
                if (list.Count is not (3 or 4))
                    throw Bad("if expects (if test then [else])", "Bad if",
                        list.Count < 3 ? "if needs a test and a result" : "if takes one result for each way",
                        "Write it such as (if (> :units 1) \"many\" \"one\").");
                return Make(IfMaker, Inner(list[1]), Inner(list[2]),
                    list.Count == 4 ? Inner(list[3]) : Constant(NilValue.Instance, env));
            case "cond":
                if (list.Count % 2 == 0)
                    throw Wrong("cond expects pairs of a test and a result", list[list.Count - 1].Position, "Bad cond",
                        "no result follows this",
                        "Put a result after it, or put :else before it if it is what to give otherwise.");
                var clauses = list.Rest.ToArray();
                var result = Constant(NilValue.Instance, env);
                for (var i = clauses.Length - 2; i >= 0; i -= 2)
                    result = clauses[i] is KeywordValue { Name: "else" }
                        ? Inner(clauses[i + 1])
                        : Make(IfMaker, Inner(clauses[i]), Inner(clauses[i + 1]), result);
                return result;
            case var junction and ("and" or "or"):
                return Make(junction == "and" ? AndMaker : OrMaker, [.. list.Rest.Select(Inner)]);
            case "let":
                return CompileLet(list, env, locals, summary);
            case "do" when list.Count == 2:
                return Inner(list[1]);
            case var word when word == "quasiquote" || word is not null && DefinitionHeads.IsLambda(word):
                return Opaque(list, env, locals);
            case "new" or "cast" or "as" when list.Count >= 3:
                return ThroughFunction(list, 2, false, env, locals, summary);
        }

        if (head is not null && Meaning(head, env) is not null)
            throw Bad($"{head.Name} cannot be used in a column expression", "Not allowed in a column expression",
                $"{head.Name} is not a value of a column",
                "Write a function of the row, such as (fn [row] (get row :units)), and give that instead.");

        if (head is not null && (head.Package is not null || head.Name.StartsWith('.')
                || head.Name.Contains('.') && !(head.Home ?? env).TryLookup(head.Name, out _)))
            return ThroughFunction(list, 1, true, env, locals, summary);

        // A keyword whose arguments read the row is a lookup in each of their values.
        var looksUp = list.First is KeywordValue && list.Rest.Any(a => ReadsRow(a, env, locals));
        if (head is null && !looksUp && ReadsRow(list.First, env, locals))
            throw Bad("The function that a column expression calls cannot itself depend on the row",
                "Function from a column", "this function is chosen by a row",
                list.First is KeywordValue key
                    ? $"To read a column, write it alone, as {key.ToSyntax()}."
                    : "Put the function's name first, and use a column only in its arguments.");
        return Make(CallMaker, [list.First, AsQuoted(list), .. list.Rest.Select(Inner)]);
    }

    // A column is read into by recursion, once for each expansion, and each level reads what is below it again. Far
    // enough down, a macro is taken not to end, long before the stack is full, as that would take minutes.
    private const int MaxColumnExpansions = 1_000;

    // Counted with the evaluator's nested expansions, so that a stack check in a macro's own body names the macro too.
    private static ColumnExpansion NestColumnExpansion(List call)
    {
        var name = call.First is Symbol head ? head.Name : call.First.ToSyntax();
        if (_nestedExpansions >= MaxColumnExpansions) throw EndlessExpansion(name, call.Position);
        if (++_nestedExpansions > RunawayExpansions) (_lastMacro, _lastMacroAt) = (name, call.Position);
        Keep(null, default); // or a stack check would find what an earlier run of expansions left here
        return default;
    }

    private readonly struct ColumnExpansion : IDisposable
    {
        public void Dispose() => _nestedExpansions--;
    }

    private static void EnsureStack(SourcePosition at)
    {
        if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw Runaway() ?? Wrong("The expression is nested too deeply", at, "Expression too deep", "too many levels here",
                "Make it in steps, with more f/with columns.");
    }

    private SExprBase Constant(SExprBase written, Environment env)
    {
        var code = Unlit(written, env);
        // Awaiting can only be done here, not later in a function.
        return code is not List || MentionsAwait(code, env)
            ? Make(ConstantMaker, code, AsQuoted(written))
            : Make(DelayedMaker, GeneratedCode.Function(false, [], [code]), AsQuoted(written));
    }

    // The code with (lit x) as x, which is all that it says outside what reads it.
    private SExprBase Unlit(SExprBase code, Environment env) => code switch
    {
        List { Count: 2 } list when ReadAs(list.First, env) == "lit" => list[1],
        List { IsEmpty: false } quoted when Is(quoted.First, "quote") || Is(quoted.First, "quasiquote") => code,
        List { IsEmpty: false } list when MentionsLit(list) =>
            List.Cons(Unlit(list.First, env), new List([.. list.Rest.Select(item => Unlit(item, env))]), list.Position),
        VectorValue vector when MentionsLit(vector) =>
            new VectorValue([.. vector.Items.Select(item => Unlit(item, env))]) { Position = vector.Position },
        _ => code
    };

    private static bool MentionsLit(SExprBase code) => Mentions(code, "lit") || Mentions(code, "lisp/lit");

    private SExprBase CompileLet(List list, Environment env, ImmutableHashSet<string> locals, bool summary)
    {
        const string Shape = "Write it such as (let [total (* :units :price)] (> total 10)).";
        if (list.Count < 3 || BindingList.Of(list[1], "let") is not { } bindings || bindings.Count % 2 != 0)
            throw Wrong("let expects (let [name value...] body...)", list.Position, "Bad let", "not a let with names and a body",
                Shape);
        if (list.Count != 3)
            throw Wrong("A let in a column expression has one expression for its body", list[3].Position, "Bad let",
                "a second expression", "Keep one expression after the names.");

        var pairs = bindings.ToArray();
        SExprBase From(int i, ImmutableHashSet<string> bound)
        {
            if (i == pairs.Length) return Compile(list[2], env, bound, summary);
            var name = pairs[i] as Symbol
                ?? throw Wrong($"let: expected a name to bind, but was given {pairs[i].ToSyntax()}", pairs[i].Position,
                    "Bad let", "this is not a name", Shape);
            var value = Compile(pairs[i + 1], env, bound, summary);
            return Make(LetMaker, new StringValue(name.Name), value, From(i + 2, bound.Add(name.Name)));
        }

        return From(0, locals);
    }

    // Code that is not read into, such as a lambda, but which sees names that a let around it binds.
    private List Opaque(SExprBase code, Environment env, ImmutableHashSet<string> locals)
    {
        var used = locals.Where(name => Mentions(code, name)).Order(StringComparer.Ordinal).ToArray();
        var function = GeneratedCode.Function(false, used.Select(n => new Symbol(n)), [Unlit(code, env)]);
        return Make(CallMaker,
            [function, AsQuoted(code), .. used.Select(n => Make(LocalMaker, new StringValue(n)))]);
    }

    // A call that is made through a function written around it, whose parameters take the place of the arguments that read
    // the row: a .NET member, or a form such as new, which has no function of its own.
    private List ThroughFunction(
        List list, int from, bool member, Environment env, ImmutableHashSet<string> locals, bool summary)
    {
        var items = list.ToArray();
        var parameters = new System.Collections.Generic.List<SExprBase>();
        var values = new System.Collections.Generic.List<SExprBase>();
        for (var i = from; i < items.Length; i++)
        {
            // A cast says which overload is meant, so it stays where it is, around its value.
            if (items[i] is List { Count: 3 } cast && ReadAs(cast.First, env, locals) is "cast" or "as")
            {
                if (!ReadsRow(cast, env, locals)) continue;
                var name = Gensym("value");
                values.Add(Compile(cast[2], env, locals, summary));
                parameters.Add(name);
                items[i] = new List(cast[0], cast[1], name);
            }
            else
            {
                var name = Gensym("value");
                values.Add(Compile(items[i], env, locals, summary));
                parameters.Add(name);
                items[i] = name;
            }
        }

        var call = List.Cons(items[0], new List([.. items[1..].Select(item => Unlit(item, env))]), list.Position);
        var function = GeneratedCode.Function(false, parameters, [call]);
        return Make(member ? MemberMaker : CallMaker, [function, AsQuoted(list), .. values]);
    }

    internal static bool IsSummary(string name) => Summaries.ContainsKey(name);

    private static readonly Dictionary<string, FrameSummaryKind> Summaries = new(StringComparer.Ordinal)
    {
        ["count"] = FrameSummaryKind.Count, ["sum"] = FrameSummaryKind.Sum, ["mean"] = FrameSummaryKind.Mean,
        ["min"] = FrameSummaryKind.Min, ["max"] = FrameSummaryKind.Max, ["median"] = FrameSummaryKind.Median,
        ["n-distinct"] = FrameSummaryKind.NDistinct, ["first"] = FrameSummaryKind.First,
        ["last"] = FrameSummaryKind.Last
    };

    // Which summary a call is, if it is one. A program's own function of the name is called instead. Count with nothing
    // counts the rows. In f/agg each summary of one thing is of the group's values of it; elsewhere count, first and last
    // are of each row's value, so only the others are summaries.
    private FrameSummaryKind? SummaryOf(List list, Environment env, ImmutableHashSet<string> locals, bool summary)
    {
        if (list.First is not Symbol { Package: null } head || !Summaries.TryGetValue(head.Name, out var kind)
            || locals.Contains(head.Name)) return null;
        if ((head.Home ?? env).TryLookup(head.Name, out var bound)
            && !IsCore(head.Name, bound)) return null;

        var given = list.Count - 1;
        return kind switch
        {
            FrameSummaryKind.Count when given == 0 => kind,
            // Elsewhere these are the core's, which say for themselves what is wrong with a call.
            FrameSummaryKind.Count or FrameSummaryKind.First or FrameSummaryKind.Last =>
                summary && (given > 1 || given == 1 && ReadsRow(list[1], env, locals)) ? kind : null,
            FrameSummaryKind.Min or FrameSummaryKind.Max => given == 1 && ReadsRow(list[1], env, locals) ? kind : null,
            _ => kind
        };
    }

    // What a summary summarises is worked out in each row, as in f/with.
    private List CompileSummary(FrameSummaryKind kind, List list, Environment env, ImmutableHashSet<string> locals)
    {
        var name = new StringValue(kind.ToString());
        if (list.Count == 1 && kind == FrameSummaryKind.Count) return Make(SummaryMaker, name, AsQuoted(list));
        if (list.Count != 2)
        {
            var written = ((Symbol)list.First).Name;
            var rows = kind == FrameSummaryKind.Count ? ", or nothing to count the rows" : "";
            throw Wrong(
                $"{written} takes one column or expression{rows}, but was given {list.Count - 1}",
                list.Count > 2 && list[2].Position.IsKnown ? list[2].Position : list.Position,
                "Wrong number of arguments", list.Count > 2 ? $"{written} takes only one" : $"{written} is given nothing",
                kind == FrameSummaryKind.Sum && list.Count > 2
                    ? $"To add columns in each row, use +, as (sum (+ {list[1].ToSyntax()} {list[2].ToSyntax()}))."
                    : $"Give it one column, as ({written} :units).");
        }

        return Make(SummaryMaker, name, AsQuoted(list), Compile(list[1], env, locals, false));
    }

    // What the head of a list is read by: the name of the form it calls, or the name written; null where the name is one
    // that the program has given to something else. col, lit and desc are only words here, with nothing bound to them,
    // so a program's own definition of one wins as it does for any other name.
    private string? ReadAs(SExprBase head, Environment env, ImmutableHashSet<string>? locals = null)
    {
        if (head is not Symbol { Package: null } symbol) return null;
        var form = Meaning(symbol, env, locals, out var named);
        if (named is not null) return form?.Form?.Name;
        if (locals is not null && IsHiddenBy(symbol, locals)) return null;
        var word = Unprefixed(symbol.Name);
        return word is "col" or "lit" or "desc" && !IsOriginal(symbol.Name) && (symbol.Home ?? env).TryLookup(symbol, out _)
            ? null
            : word;
    }

    private bool IsColumnSyntax(List list, Environment env, ImmutableHashSet<string> locals) =>
        !list.IsEmpty && ReadAs(list.First, env, locals) is "col" or "lit" or "desc";

    // Whether code depends on the row: it names a column, or a name that a let has bound to something that does.
    private bool ReadsRow(SExprBase code, Environment env, ImmutableHashSet<string> locals)
    {
        EnsureStack(code.Position);
        switch (code)
        {
            case KeywordValue:
                return true;
            case Symbol symbol:
                return symbol.Home is null && locals.Contains(symbol.Name);
            case VectorValue or MapValue or SetValue:
                return locals.Any(name => Mentions(code, name));
            case not List { IsEmpty: false }:
                return false;
        }

        var list = (List)code;
        if (list is { Count: 1 } && SummaryOf(list, env, locals, false) is not null) return true;
        bool Any(IEnumerable<SExprBase> items) => items.Any(item => ReadsRow(item, env, locals));
        switch (ReadAs(list.First, env, locals))
        {
            case "quote":
                return false;
            case var word when word == "quasiquote" || word is not null && DefinitionHeads.IsLambda(word):
                return locals.Any(name => Mentions(list, name));
            case "col":
                return true;
            case "lit":
                // (lit :x) is the keyword itself.
                return false;
            // The names and values of a let are read as they are when written in a list.
            case "let" when list.Count > 1 && list[1] is VectorValue bindings:
                return Any(bindings.Items) || Any(list.Rest.Rest);
            case "cond":
                return list.Rest.Where((item, i) => i % 2 == 1 || item is not KeywordValue { Name: "else" })
                    .Any(item => ReadsRow(item, env, locals));
        }

        if (!IsColumnSyntax(list, env, locals) && TryExpandOnce(list, env, out var expansion))
        {
            using (NestColumnExpansion(list)) return ReadsRow(expansion, env, locals);
        }

        return Any(list);
    }

    private static bool Mentions(SExprBase code, string name) => code switch
    {
        Symbol symbol => symbol.Name == name,
        List list => list.Any(item => Mentions(item, name)),
        VectorValue vector => vector.Items.Any(item => Mentions(item, name)),
        SetValue set => set.Items.Any(item => Mentions(item, name)),
        MapValue map => map.Items.Any(e => Mentions(e.Key, name) || Mentions(e.Value, name)),
        _ => false
    };

    // ---- working it out

    // The group of each row, and how many groups there are. With no Ids, every row is in one group.
    private sealed record Grouping(int[]? Ids, int Count)
    {
        public static readonly Grouping Whole = new(null, 1);
    }

    // What an expression is being worked out for: rows of the frame or, where PerGroup, groups of them. All of them where
    // Selected is null. Locals is what each name that a let has bound holds for those, and Lets what it was bound to.
    private sealed record Rows(string Verb, FrameValue Frame, Grouping Group, bool PerGroup)
    {
        public int[]? Selected { get; init; }
        public ImmutableDictionary<string, FrameColumn> Locals { get; init; } =
            ImmutableDictionary<string, FrameColumn>.Empty;
        public ImmutableList<(string Name, FrameExpression Value)> Lets { get; init; } =
            ImmutableList<(string, FrameExpression)>.Empty;

        /// <summary>For each group, what the summaries came to, where they were worked out a batch at a time.</summary>
        public IReadOnlyDictionary<SummaryExpression, FrameColumn>? Summarised { get; init; }

        public int Count => Selected?.Length ?? (PerGroup ? Group.Count : Frame.Height);

        /// <summary>Some of these, given by their place among them.</summary>
        public Rows Only(int[] places) => this with
        {
            Selected = Selected is null ? places : [.. places.Select(p => Selected[p])],
            Locals = Locals.ToImmutableDictionary(e => e.Key, e => e.Value.Take(places))
        };
    }

    /// <summary>The columns an expression reads, or null if it is a function of a row, which may read any.</summary>
    internal IReadOnlySet<string>? ColumnsRead(FrameExpression expression)
    {
        if (expression is ConstantExpression constant && DotNet.IsFunction(ValueOf(constant))) return null;
        var names = new HashSet<string>(StringComparer.Ordinal);
        void Walk(FrameExpression part)
        {
            if (part is ColumnExpression column) names.Add(column.Name);
            foreach (var inner in part.Parts) Walk(inner);
        }

        Walk(expression);
        return names;
    }

    // What an expression comes to in each row of a frame, or in each group of it where perGroup.
    private FrameColumn ValuesOf(
        string verb, FrameValue frame, SExprBase made, Grouping? group = null, bool perGroup = false)
    {
        var expression = (FrameExpression)made;
        RequireColumns(verb, frame, expression);
        var rows = new Rows(verb, frame, group ?? Grouping.Whole, perGroup);

        // An expression that reads nothing and gives a function is a function of the row.
        if (expression is ConstantExpression constant && rows.Count > 0 && DotNet.IsFunction(ValueOf(constant)))
        {
            if (perGroup)
                throw Wrong($"{verb}: a function here needs the columns to be called with, as (my-function :units)",
                    constant.Written.Position, "Summary without columns", "this function is given nothing",
                    "Call it on the columns it summarises, such as (my-function :units).");
            var values = new SExprBase[frame.Height];
            for (var row = 0; row < values.Length; row++)
            {
                EvalException broke;
                try
                {
                    values[row] = Invoke(constant.Value!, [frame.Row(row)], default);
                    continue;
                }
                catch (EvalException e) when (!e.Position.IsKnown && e.Fault is null)
                {
                    broke = e;
                }

                {
                    var failed = FailedIn(broke, $"{verb}: the function of a row failed", "this function failed",
                        $"{verb} calls it with one row, a map of its columns, such as (fn [row] (get row :units)).");
                    throw new EvalException(failed.Message, constant.Written.Position, broke.InnerException)
                    {
                        Details = failed.Shown, InExpansion = true
                    };
                }
            }

            return FrameColumn.Of("", values);
        }

        return Work(expression, rows);
    }

    private static SourcePosition PositionOf(FrameExpression expression) => expression switch
    {
        ColumnExpression column => column.Written.Position,
        ConstantExpression constant => constant.Written.Position,
        CallExpression call => call.Written.Position,
        SummaryExpression summary => summary.Written.Position,
        _ => expression.Parts.Select(PositionOf).FirstOrDefault(p => p.IsKnown)
    };

    // Every column is looked for first, so that a wrong name is told whatever the rows hold.
    private static void RequireColumns(string verb, FrameValue frame, FrameExpression expression)
    {
        if (expression is ColumnExpression column && frame.Column(column.Name) is null)
        {
            var names = frame.Columns.Select(c => c.Name).ToList();
            var error = Wrong($"{verb}: there is no column :{column.Name}; the columns are {ColumnList(frame)}. "
                + $"To mean the keyword itself, write (lit :{column.Name})", column.Written.Position,
                "Unknown column", $"the frame has no :{column.Name} column",
                Suggest.DidYouMeanKeyword(column.Name, names)
                ?? $"{OneOfColumns(frame)} To mean the keyword itself, write (lit :{column.Name}).");
            var at = column.Written.Position;
            throw new EvalException(error.Detail, at)
            {
                Details = error.Details! with
                {
                    Fixes = FixEdits.Renames(at, column.Name, Suggest.Similar(column.Name, names))
                },
                InExpansion = true
            };
        }

        foreach (var part in expression.Parts) RequireColumns(verb, frame, part);
    }

    private SExprBase ValueOf(ConstantExpression constant) =>
        constant.Value ??= constant.Delayed ? Invoke(constant.Source, [], default) : constant.Source;

    private FrameColumn Work(FrameExpression expression, Rows rows)
    {
        switch (expression)
        {
            case ColumnExpression column when rows.PerGroup:
                var summarise = rows.Frame.Column(column.Name)!.Type.IsNumeric() ? "sum" : "first";
                var needs = $"{rows.Verb}: :{column.Name} has a value in every row, but a summary needs one value for each group";
                throw new EvalException($"{needs}. Summarise it, as ({summarise} :{column.Name})", column.Written.Position)
                {
                    InExpansion = true,
                    Details = Says("Column outside a summary", "this has a value in every row",
                        $"Summarise it, as ({summarise} :{column.Name}), or group by it.") with { Text = needs }
                };
            case ColumnExpression column:
                var held = rows.Frame.Column(column.Name)!;
                return rows.Selected is null ? held : held.Take(rows.Selected);
            case ConstantExpression constant:
                // With no rows the value is not asked for, though one that is to hand still says the column's type.
                return rows.Count == 0 && constant is { Delayed: true, Value: null }
                    ? FrameColumn.Of("", [])
                    // The one cell, typed, repeated for each row.
                    : FrameColumn.Of("", [ValueOf(constant)]).Repeat(rows.Count);
            case LocalExpression local:
                return rows.Locals[local.Name];
            case LetExpression let:
                return Work(let.Body, rows with
                {
                    Locals = rows.Locals.SetItem(let.Name, Work(let.Value, rows)),
                    Lets = rows.Lets.Add((let.Name, let.Value))
                });
            case SummaryExpression summary when rows.Summarised is { } done:
                return rows.Selected is null ? done[summary] : done[summary].Take(rows.Selected);
            case SummaryExpression summary:
                return WorkSummary(summary, rows);
            case IfExpression branch:
                return WorkIf(branch, rows);
            case LogicalExpression logical:
                return WorkLogical(logical, rows);
            default:
                return WorkCall((CallExpression)expression, rows);
        }
    }

    // Each branch is only worked out for the rows that take it, so that it can rely on the test.
    private FrameColumn WorkIf(IfExpression branch, Rows rows)
    {
        var test = Work(branch.Test, rows);
        var (whenTrue, whenFalse) = Split(test);
        if (whenFalse.Length == 0) return Work(branch.Then, rows);
        if (whenTrue.Length == 0) return Work(branch.Else, rows);

        var then = Work(branch.Then, rows.Only(whenTrue));
        var otherwise = Work(branch.Else, rows.Only(whenFalse));
        if (then.Merge(otherwise, whenTrue, whenFalse) is { } merged) return merged;

        var values = new SExprBase[rows.Count];
        Scatter(then, whenTrue, values);
        Scatter(otherwise, whenFalse, values);
        return FrameColumn.Of("", values);
    }

    private static void Scatter(FrameColumn column, int[] places, SExprBase[] values)
    {
        for (var i = 0; i < places.Length; i++) values[places[i]] = column[i];
    }

    private static (int[] True, int[] False) Split(FrameColumn test)
    {
        var truths = Truthy(test);
        return (FrameSimd.Places(truths, true), FrameSimd.Places(truths, false));
    }

    // Whether each cell counts as true.
    private static ReadOnlySpan<bool> Truthy(FrameColumn test)
    {
        var truths = FrameKernels.Truths(test);
        if (!truths.IsEmpty) return truths;
        var cells = new bool[test.Length];
        for (var i = 0; i < cells.Length; i++) cells[i] = IsTruthy(test[i]);
        return cells;
    }

    // What is left to decide is worked out only for the rows that are not decided yet.
    private FrameColumn WorkLogical(LogicalExpression logical, Rows rows)
    {
        if (logical.Arguments.Length == 0)
        {
            var none = new SExprBase[rows.Count];
            Array.Fill(none, logical.Or ? NilValue.Instance : BooleanValue.True);
            return FrameColumn.Of("", none);
        }

        var first = Work(logical.Arguments[0], rows);
        if (logical.Arguments.Length == 1) return first;

        var columns = new System.Collections.Generic.List<(int[] Places, FrameColumn Values)>();
        var places = Enumerable.Range(0, rows.Count).ToArray();
        var column = first;
        for (var i = 0; ; i++)
        {
            columns.Add((places, column));
            if (i == logical.Arguments.Length - 1) break;
            var (whenTrue, whenFalse) = Split(column);
            var undecided = logical.Or ? whenFalse : whenTrue;
            if (undecided.Length == 0) break;
            var at = places;
            places = [.. undecided.Select(p => at[p])];
            column = Work(logical.Arguments[i + 1], rows.Only(places));
        }

        // Where every one is true or false, as comparisons are, no value need be made of them.
        if (columns.All(c => c.Values.Length == 0 || !FrameKernels.Truths(c.Values).IsEmpty))
        {
            var result = new bool[rows.Count];
            foreach (var (at, values) in columns)
            {
                var truths = FrameKernels.Truths(values);
                for (var i = 0; i < at.Length; i++) result[at[i]] = truths[i];
            }

            return FrameColumn.Bools("", result, null);
        }

        var cells = new SExprBase[rows.Count];
        foreach (var (at, values) in columns) Scatter(values, at, cells);
        return FrameColumn.Of("", cells);
    }

    // ---- calls

    /// <summary>Calls every function a row at a time, so that a test can compare that with the loops over columns.</summary>
    internal bool NoFrameLoops { get; init; }

    /// <summary>How many calls column expressions have made for single rows.</summary>
    internal long FrameRowsCalled { get; private set; }

    // The operator that a call is, if its function is a core one that expressions know.
    private FrameOperator? OperatorOf(CallExpression call)
    {
        if (call.Member) return null;
        foreach (var (name, known) in FrameOperator.All)
            if (IsCore(name, call.Function))
                return known;
        return null;
    }

    private FrameColumn WorkCall(CallExpression call, Rows rows)
    {
        var at = call.Written.Position;
        var written = call.Written as List;
        var core = OperatorOf(call);

        // Out of a summary, a function that does not work value by value is given all of a group's values.
        if (rows.PerGroup && !call.Member && core is null && call.Arguments.Any(a => IsRowLevel(a, rows)))
            return PerGroup(call, rows);

        // A loop over columns can be given a constant as one cell, which spares making a column of it.
        var single = rows.Count > 1 && core is { } known
            && (known.Function is not null && call.Arguments.Length > 1
                || call.Arguments.Length == 2 && (known.Arithmetic is not null || known.Comparison is not null));
        var args = call.Arguments.Select(a => single && a is ConstantExpression constant
            ? FrameColumn.Of("", [ValueOf(constant)])
            : Work(a, rows)).ToArray();

        Exception failure;
        try
        {
            if (!NoFrameLoops && core?.Kernel(args) is { } result) return result;
            if (single)
                for (var i = 0; i < args.Length; i++)
                    if (args[i].Length != rows.Count) args[i] = args[i].Repeat(rows.Count);
            return PerRow(call, core, args, rows.Count);
        }
        catch (EvalException e) when (!e.Position.IsKnown && at.IsKnown)
        {
            failure = e;
        }
        catch (DivideByZeroException e) when (at.IsKnown)
        {
            failure = e;
        }
        catch (OverflowException e)
        {
            failure = e;
        }

        // Thrown out of the catches, so that it is placed here.
        var placed = failure switch
        {
            EvalException raised => PlaceIn(raised, written, at),
            DivideByZeroException zero => DividedByZero(zero, [new IntValue(1), new IntValue(0)], written, at,
                "Divide by a number that is not zero, or leave those rows out first with f/where."),
            _ => Overflowed(at, failure)
        };
        throw placed;
    }

    private static EvalException Overflowed(SourcePosition at, Exception cause) => Wrong(
        "A result is too large for the type of its column", at,
        "Numeric overflow", "a result here is too large for its type",
        "Make one of the numbers a double first, such as (double :units).", cause);

    private void RequireFunction(CallExpression call)
    {
        if (!IsCallable(call.Function) && call.Written is List { IsEmpty: false } form)
            throw NotAFunction(form, call.Function);
    }

    private FrameColumn PerRow(CallExpression call, FrameOperator? core, FrameColumn[] args, int count)
    {
        RequireFunction(call);

        var rule = core?.Nil ?? FrameNilRule.Given;
        var written = call.Written as List;
        var at = call.Written.Position;
        FrameRowsCalled += count;
        var values = new SExprBase[count];
        // A member is given what a column holds only where it holds something.
        var fromRow = call.Arguments.Select(a => call.Member && a is not ConstantExpression).ToArray();
        for (var row = 0; row < count; row++)
        {
            var given = new SExprBase[args.Length];
            var nil = false;
            for (var i = 0; i < args.Length; i++)
            {
                given[i] = args[i][row];
                if (given[i] is NilValue && (rule != FrameNilRule.Given || fromRow[i])) nil = true;
            }

            values[row] = nil ? rule == FrameNilRule.False ? BooleanValue.False : NilValue.Instance
                : core?.Arithmetic == FrameArithmetic.Divide ? Quotient(call.Function, given, written, at)
                : Invoke(call.Function, given, at, written);
        }

        return FrameColumn.Of("", values);
    }

    // As / in a whole column does it: two whole numbers give a double.
    private SExprBase Quotient(SExprBase divide, SExprBase[] args, List? written, SourcePosition at)
    {
        static bool Whole(SExprBase value) => value is ByteValue or IntValue or BigIntValue;

        var total = args.Length == 1 ? new IntValue(1) : args[0];
        for (var i = args.Length == 1 ? 0 : 1; i < args.Length; i++)
        {
            if (Whole(total) && Whole(args[i]))
            {
                if (IsZero(args[i])) throw new DivideByZeroException();
                total = new DoubleValue(ToDouble(total) / ToDouble(args[i]));
            }
            else
            {
                total = Invoke(divide, [total, args[i]], at, written);
            }
        }

        return total;
    }
}
