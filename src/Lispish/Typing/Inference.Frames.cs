namespace Lispish;

// The columns that go through the verbs of lispish.frames: what each verb gives of the columns that it is given, and the
// types of the expressions written in it. Where the columns cannot be told, such as after a computed name, they are open
// or unknown and nothing is said of them.
internal sealed partial class Inference
{
    private sealed record FrameIn(string Kind, ShapeType? Columns, ShapeType? Keys, Inferred Found);

    private bool Frames(string verb, List call, out Inferred? result)
    {
        var args = call.Rest.ToArray();
        result = null;
        switch (verb)
        {
            case "columns" or "rows" or "from":
                result = Made("Frame", Source(verb, args));
                return true;
            case "read" or "scan" or "parse-csv" or "parse-markdown" or "parse-html" or "parse-json":
                result = Made(verb == "scan" ? "Plan" : "Frame", Given(args));
                return true;
            case "bar" or "line" or "scatter" or "histogram":
                Charted(verb, args);
                return false;
        }

        if (args.Length == 0 || FrameOf(args[0]) is not { } frame) return false;
        var columns = frame.Columns;
        var from = frame.Found;
        var rest = args[1..];
        switch (verb)
        {
            case "lazy":
                result = Made("Plan", columns);
                return true;
            case "collect":
                result = frame.Kind != "Plan" ? Made(frame.Kind, columns, frame.Keys)
                    : Made(frame.Keys is null ? "Frame" : "GroupedFrame", columns, frame.Keys);
                return true;
            case "where" or "with" or "sort-by" or "group-by" or "agg" or "select" or "drop" or "rename" or "head" or "tail"
                or "distinct" or "drop-missing" or "fill-missing" or "append" or "join" or "pivot-longer" or "pivot-wider":
                result = Made(Given(verb, frame, rest, call), from);
                return true;
            case "column" or "cell" or "row" when columns is not null:
                result = Held(verb, columns, rest, from);
                return true;
            default:
                return false;
        }
    }

    private (string Kind, ShapeType? Columns, ShapeType? Keys) Given(string verb, FrameIn frame, SExprBase[] rest, List call)
    {
        var (kind, columns, keys) = (frame.Kind, frame.Columns, frame.Keys);
        var from = frame.Found;
        var by = "f/" + verb;
        switch (verb)
        {
            case "where":
                if (rest is [var test]) Tested(by, test, columns, from, call);
                return (kind, columns, keys);
            case "sort-by":
                foreach (var key in rest) ExpressionType(by, key, columns, from);
                return (kind, columns, keys);
            case "with":
                var withed = columns;
                for (var i = 0; i + 1 < rest.Length; i += 2)
                {
                    var type = ExpressionType(by, rest[i + 1], withed, from) ?? TypeExpr.Any;
                    if (withed is null) continue;
                    withed = Name(rest[i]) is { } name ? Set(withed, name, type) : Opened(withed);
                }

                return (kind, withed, keys);
            case "group-by":
                var grouping = new List<ShapeEntry>();
                var certain = true;
                foreach (var key in rest)
                    if (Name(key) is { } column)
                        grouping.Add(new(column, Column(by, column, key, columns, from) ?? TypeExpr.Any));
                    else if (key is List { Count: 2, First: Symbol { Name: "col" } } col && Name(col[1]) is { } named)
                        grouping.Add(new(named, Column(by, named, col[1], columns, from) ?? TypeExpr.Any));
                    else if (key is List { Count: 2, First: KeywordValue name } computed)
                        grouping.Add(new(name.Name, ExpressionType(by, computed[1], columns, from) ?? TypeExpr.Any));
                    else certain = false;
                // Every verb on a plan gives a plan, a grouped one too.
                return (kind == "Plan" ? "Plan" : "GroupedFrame", columns, new ShapeType([.. grouping]) { Open = !certain });
            case "agg":
                var made = keys?.Entries.ToList() ?? [];
                var open = keys?.Open ?? false;
                for (var i = 0; i + 1 < rest.Length; i += 2)
                {
                    var type = SummaryType(by, rest[i + 1], columns, from) ?? TypeExpr.Any;
                    if (Name(rest[i]) is { } name) made.Add(new(name, type));
                    else open = true;
                }

                return (kind == "Plan" ? "Plan" : "Frame", columns is null && keys is null ? null : new ShapeType([.. made]) { Open = open }, null);
            case "select":
            {
                var picked = new List<ShapeEntry>();
                var computed = false;
                foreach (var written in rest)
                    if (Name(written) is not { } name) computed = true;
                    else picked.Add(new(name, Column(by, name, written, columns, from) ?? TypeExpr.Any));
                return (kind, columns is null && (computed || picked.Count == 0) ? null
                    : new ShapeType([.. picked]) { Open = computed }, null);
            }
            case "drop":
            {
                var dropped = Named(by, rest, columns, from, out var computed);
                if (columns is null) return (kind, null, null);
                var left = new ShapeType([.. columns.Entries.Where(e => !dropped.Contains(e.Key))]) { Open = columns.Open };
                return (kind, computed ? Uncertain(left) : left, null);
            }
            case "rename":
            {
                var names = new Dictionary<string, string?>(StringComparer.Ordinal);
                var computed = false;
                for (var i = 0; i + 1 < rest.Length; i += 2)
                    if (Name(rest[i]) is not { } old) computed = true;
                    else
                    {
                        Column(by, old, rest[i], columns, from);
                        names[old] = Name(rest[i + 1]);
                        computed |= names[old] is null;
                    }

                if (columns is null) return (kind, null, null);
                var renamed = new ShapeType([.. columns.Entries
                        .Where(e => !names.TryGetValue(e.Key, out var to) || to is not null)
                        .Select(e => names.TryGetValue(e.Key, out var to) ? e with { Key = to! }
                            // The column that a computed name renames may be any of them.
                            : e)]) { Open = columns.Open };
                return (kind, computed ? Uncertain(renamed) : renamed, null);
            }
            case "head" or "tail":
                return (kind, columns, keys);
            case "distinct":
                Named(by, rest, columns, from, out _);
                return (kind, columns, keys);
            case "drop-missing":
            {
                var named = Named(by, rest, columns, from, out var computed);
                return (kind, columns is null || computed ? columns
                    : With(columns, e => rest.Length == 0 || named.Contains(e.Key) ? e with { Type = NotNil(e.Type) } : e), null);
            }
            case "fill-missing":
            {
                var filled = Named(by, [.. rest.Where((_, i) => i % 2 == 0)], columns, from, out _);
                var values = new Dictionary<string, SExprBase>(StringComparer.Ordinal);
                for (var i = 0; i + 1 < rest.Length; i += 2)
                    if (Name(rest[i]) is { } column)
                        values[column] = rest[i + 1];
                return (kind, columns is null ? null
                    : With(columns, e => filled.Contains(e.Key) && values.TryGetValue(e.Key, out var value)
                        ? e with { Type = Filled(e.Type, value) }
                        : e), null);
            }
            case "append":
                foreach (var other in rest)
                {
                    var added = FrameOf(other);
                    if (added?.Kind == "Plan") kind = "Plan";
                    columns = columns is null ? null : Appended(columns, added?.Columns);
                }

                return (kind, columns, null);
            case "join":
                return (rest.Length > 0 && FrameOf(rest[0])?.Kind == "Plan" ? "Plan" : kind, Joined(by, columns, rest, from), null);
            case "pivot-longer":
                return (kind, Longer(by, columns, rest, from), null);
            default:
                return (kind, Wider(by, columns, rest, from), null);
        }
    }

    // A column that is filled with a value of another type is made again from what it then holds.
    private TypeExpr Filled(TypeExpr type, SExprBase value)
    {
        if (value is NilValue) return type;
        var cells = NotNil(type);
        if (TypeOf(value) is not { } found) return TypeExpr.Any;
        var fill = Cell(found.Type);
        return fill.Equals(cells) || fill is NamedType { Name: "Int64" } && cells is NamedType { Name: "Double" or "Decimal" }
            ? cells
            : TypeExpr.Any;
    }

    private FrameIn? FrameOf(SExprBase code) =>
        TypeOf(code) is { } found && TypeSubstitution.WithoutNil(found.Type) is NamedType { Name: var kind } type
        && FrameSchema.IsFrame(kind)
            ? new FrameIn(kind, FrameSchema.Of(type),
                type.Arguments is [_, ShapeType keys] ? keys : null, found)
            : null;

    private static Inferred Made(string kind, ShapeType? columns, ShapeType? keys = null) =>
        new(columns is null ? new NamedType(kind)
            : keys is null ? new NamedType(kind, columns) : new NamedType(kind, columns, keys));

    private static Inferred Made((string Kind, ShapeType? Columns, ShapeType? Keys) made, Inferred from) =>
        Made(made.Kind, made.Columns, made.Keys) with { At = from.At };

    // The name of a column that is written out.
    private static string? Name(SExprBase written) => written switch
    {
        KeywordValue keyword => keyword.Name,
        StringValue text => text.Value,
        _ => null
    };

    private static ShapeType Opened(ShapeType columns) => new([.. columns.Entries]) { Open = true };

    // Where a computed name may have taken any of the columns, none is certain to be there.
    private static ShapeType Uncertain(ShapeType columns) =>
        new([.. columns.Entries.Select(e => e with { Optional = true })]) { Open = true };

    private static ShapeType With(ShapeType columns, Func<ShapeEntry, ShapeEntry> change) =>
        new([.. columns.Entries.Select(change)]) { Open = columns.Open };

    private static ShapeType Set(ShapeType columns, string name, TypeExpr type) =>
        columns.Entries.Any(e => e.Key == name)
            ? With(columns, e => e.Key == name ? new(name, type) : e)
            : new([.. columns.Entries, new ShapeEntry(name, type)]) { Open = columns.Open };

    // The type of a column, which is reported where there is certain to be none by the name.
    private TypeExpr? Column(string verb, string name, SExprBase written, ShapeType? columns, Inferred from)
    {
        if (columns is null) return null;
        if (columns.Entries.FirstOrDefault(e => e.Key == name) is { } entry)
            return entry.Type.Equals(TypeExpr.Any) ? null : entry.Type;
        if (columns.Open || !written.Position.IsKnown) return null;
        var names = columns.Entries.Select(e => e.Key).ToList();
        var list = string.Join(" ", names.Select(n => ":" + n));
        source.UnknownColumn($"{verb}: there is no column :{name}; the columns are {list}", written.Position,
            $"there is no column :{name}; the columns are {list}",
            Suggest.DidYouMeanKeyword(name, names) ?? (names.Count == 0 ? "The frame has no columns." : $"The columns are {list}."),
            name, [.. Suggest.Similar(name, names)], from);
        return null;
    }

    private HashSet<string> Named(string verb, SExprBase[] written, ShapeType? columns, Inferred from, out bool computed)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        computed = false;
        foreach (var item in written)
            if (Name(item) is { } name)
            {
                Column(verb, name, item, columns, from);
                names.Add(name);
            }
            else computed = true;

        return names;
    }

    private void Tested(string verb, SExprBase test, ShapeType? columns, Inferred from, List call)
    {
        var type = ExpressionType(verb, test, columns, from);
        if (type is null || !(ReadsRow(test) || TypeSyntax.IsLiteral(test))) return;
        if (Unify.Never(NotNil(type), new NamedType("Boolean")))
            source.Report($"{verb}: the test must be Boolean, but {Said(test)} is {Article(Unify.Show(type))}",
                PositionOf(test, call), $"the test must be Boolean, but this is {Article(Unify.Show(type))}", from,
                "Compare it with something, as in (> :units 0).");
    }

    private static bool ReadsRow(SExprBase code) => code switch
    {
        KeywordValue => true,
        List { IsEmpty: false, First: Symbol { Name: "lit" } } => false,
        List { IsEmpty: false, First: Symbol { Name: "col" } } => true,
        List list => list.Any(ReadsRow),
        _ => false
    };

    private static readonly HashSet<string> Comparisons = ["=", "not=", "<", ">", "<=", ">="];

    private static readonly HashSet<string> Arithmetic = ["+", "-", "*", "/", "mod", "rem", "inc", "dec", "abs", "min", "max"];

    // What an expression over the columns comes to for a row, or null where that cannot be told.
    private TypeExpr? ExpressionType(string verb, SExprBase code, ShapeType? columns, Inferred from)
    {
        if (code is KeywordValue key) return Column(verb, key.Name, key, columns, from);
        if (code is not List { IsEmpty: false } call) return code is VectorValue or MapValue ? null : TypeOf(code)?.Type;
        var args = call.Rest.ToArray();
        TypeExpr? Of(SExprBase item) => ExpressionType(verb, item, columns, from);

        if (call.First is KeywordValue) return null;
        if (call.First is not Symbol head) return null;
        if (head.Name.StartsWith('.'))
        {
            foreach (var arg in args) Of(arg);
            return null;
        }

        switch (head.Name)
        {
            case "col" when args is [var named]:
                return Name(named) is { } name ? Column(verb, name, named, columns, from) : null;
            case "lit" when args is [var literal]:
                return TypeOf(literal)?.Type;
            case "desc" when args is [var inner]:
                return Of(inner);
        }

        if (head.Name is "sum" or "mean" or "median" or "n-distinct" && args.Length == 1 && source.CalleeOf(head) is null)
            return SummaryType(verb, call, columns, from);

        if (!source.IsLanguage(head))
        {
            // What a macro does with what is written in it cannot be told.
            if (source.CalleeOf(head) is null) return null;
            foreach (var arg in args) Of(arg);
            return TypeOf(new List([head, .. args.Select(_ => (SExprBase)new Symbol("_"))]))?.Type;
        }

        switch (head.Name)
        {
            case "if" when args.Length >= 2:
                Of(args[0]);
                var then = Of(args[1]);
                var otherwise = args.Length > 2 ? Of(args[2]) : TypeExpr.Nil;
                return then is null || otherwise is null ? null : Unify.Join(then, otherwise);
            case "cond":
                TypeExpr? joined = null;
                var unknown = false;
                for (var i = 0; i + 1 < args.Length; i += 2)
                {
                    if (args[i] is not KeywordValue { Name: "else" }) Of(args[i]);
                    if (Of(args[i + 1]) is { } type) joined = joined is null ? type : Unify.Join(joined, type);
                    else unknown = true;
                }

                return unknown ? null : joined;
            case "not":
                foreach (var arg in args) Of(arg);
                return new NamedType("Boolean");
            // What and or or gives is the value that decides it, and not only true or false.
            case "and" or "or":
                var decided = args.Select(Of).ToList();
                return decided.Count > 0 && decided.All(t => t?.ToString() == "Boolean") ? new NamedType("Boolean") : null;
            // Of one column these are summaries of it, whatever it holds.
            case "min" or "max" when args is [var only]:
                return Of(only);
            case "str":
                foreach (var arg in args) Of(arg);
                return new NamedType("String");
        }

        if (Comparisons.Contains(head.Name))
        {
            var sides = args.Select(a => (Written: a, Type: Of(a))).ToArray();
            for (var i = 0; i + 1 < sides.Length; i++) Compared(head.Name, sides[i], sides[i + 1], call, from);
            return new NamedType("Boolean");
        }

        if (Arithmetic.Contains(head.Name)) return Numeric(verb, head.Name, args, columns, from, call);

        if (source.CalleeOf(head) is null) return null;
        foreach (var arg in args) Of(arg);
        return source.CalleeOf(head) is Callable.Library { Signature.Result: { } result } && !result.Equals(TypeExpr.Any)
               && !Unify.HasVariables(result)
            ? result
            : null;
    }

    // What a value is for comparing: numbers compare with numbers, and otherwise like with like.
    private static string? Group(TypeExpr? type) => type is null ? null : NotNil(type) switch
    {
        NamedType { Name: "Integer" or "Int32" or "Int64" or "Double" or "Decimal" or "Number" or "Byte" or "Ratio" } => "number",
        NamedType { Name: "String" } => "string",
        NamedType { Name: "Boolean" } => "boolean",
        NamedType { Name: "DateTime" } => "date",
        _ => null
    };

    private void Compared(string op, (SExprBase Written, TypeExpr? Type) left, (SExprBase Written, TypeExpr? Type) right,
        List call, Inferred from)
    {
        if (Group(left.Type) is not { } a || Group(right.Type) is not { } b || a == b) return;
        // Equality of unlike values is only ever false, and ordering them fails; either is a mistake.
        var column = left.Written is KeywordValue || right.Written is not KeywordValue ? left : right;
        var other = column.Written == left.Written ? right : left;
        source.Report(
            $"{op}: {Said(column.Written)} is {Article(Unify.Show(column.Type!))}, compared with {Article(Unify.Show(other.Type!))}",
            PositionOf(other.Written, call),
            $"{Said(column.Written)} is {Article(Unify.Show(column.Type!))}, compared with {Article(Unify.Show(other.Type!))}", from,
            $"Compare it with {Article(Unify.Show(NotNil(column.Type!)))}.");
    }

    private TypeExpr? Numeric(string verb, string op, SExprBase[] args, ShapeType? columns, Inferred from, List call)
    {
        var types = new List<TypeExpr>();
        var known = true;
        foreach (var arg in args)
        {
            if (ExpressionType(verb, arg, columns, from) is not { } type)
            {
                known = false;
                continue;
            }

            if (Group(type) is "string" or "boolean")
                source.Report($"{op}: {Said(arg)} is {Article(Unify.Show(type))}, but a number is needed",
                    PositionOf(arg, call), $"{Said(arg)} is {Article(Unify.Show(type))}, but a number is needed", from, "Give a number, or convert it first.");
            types.Add(type);
        }

        if (!known || types.Count == 0 || types.Any(t => Group(t) != "number")) return null;
        var names = types.Select(t => ((NamedType)NotNil(t)).Name).ToList();
        var result = names.Contains("Double") ? "Double"
            : names.Contains("Decimal") ? "Decimal"
            : names.All(n => n is "Integer" or "Int32" or "Int64" or "Byte") ? op == "/" ? "Double" : "Int64"
            : "Number";
        var missing = types.Any(t => t != NotNil(t));
        return missing ? new UnionType(new NamedType(result), TypeExpr.Nil) : new NamedType(result);
    }

    private TypeExpr? SummaryType(string verb, SExprBase code, ShapeType? columns, Inferred from)
    {
        if (code is not List { IsEmpty: false, First: Symbol head } call)
            return ExpressionType(verb, code, columns, from);
        var args = call.Rest.ToArray();
        var summary = head.Name is "count" or "sum" or "mean" or "median" or "min" or "max" or "n-distinct" or "first" or "last";
        if (!summary || args.Length > 1) return ExpressionType(verb, code, columns, from);
        var type = args is [var of] ? ExpressionType(verb, of, columns, from) : null;
        if (head.Name is "count" or "n-distinct") return new NamedType("Int64");
        if (type is null) return null;
        var name = (NotNil(type) as NamedType)?.Name;
        var nullable = type != NotNil(type);
        TypeExpr Maybe(string result) => nullable ? new UnionType(new NamedType(result), TypeExpr.Nil) : new NamedType(result);
        return head.Name switch
        {
            "sum" => Group(type) == "number" ? NotNil(type) : null,
            "mean" => Group(type) == "number" ? Maybe(name is "Decimal" or "Double" ? name : "Double") : null,
            "median" => Group(type) == "number" ? Maybe(name == "Decimal" ? "Decimal" : "Double") : null,
            _ => type
        };
    }

    // The columns that are written out to f/columns, f/rows and f/from.
    private ShapeType? Source(string verb, SExprBase[] args)
    {
        if (verb == "columns")
        {
            var columns = new List<ShapeEntry>();
            if (args.Length % 2 != 0) return null;
            for (var i = 0; i < args.Length; i += 2)
            {
                if (Name(args[i]) is not { } name) return null;
                columns.Add(new(name, CellsOf(args[i + 1] is VectorValue vector ? vector.Items : null, args[i + 1])));
            }

            return new ShapeType([.. columns]);
        }

        if (verb == "rows")
        {
            if (args is not [VectorValue names, var data] || names.Items.Select(Name).ToArray() is var keys && keys.Contains(null))
                return null;
            var rows = data is VectorValue written && written.Items.All(r => r is VectorValue)
                ? written.Items.Cast<VectorValue>().ToList()
                : null;
            return new ShapeType([.. names.Items.Select((n, i) => new ShapeEntry(Name(n)!, rows is null || rows.Any(r => r.Items.Count() <= i)
                ? TypeExpr.Any
                : CellsOf(rows.Select(r => r.Items.ElementAt(i)), null)))]);
        }

        if (args is not [var items]) return null;
        if (items is VectorValue { Items: var maps } && maps.Any() && maps.All(m => m is MapValue))
        {
            var rows = maps.Cast<MapValue>().ToList();
            if (rows.Any(r => r.Items.Keys.Any(k => Name(k) is null))) return null;
            var keys = rows.SelectMany(r => r.Items.Keys.OrderBy(k => (k.Position.Line, k.Position.Column))).Select(k => Name(k)!)
                .Distinct().ToList();
            return new ShapeType([.. keys.Select(key => new ShapeEntry(key, CellsOf(rows.Select(r =>
                r.Items.FirstOrDefault(e => Name(e.Key) == key).Value ?? NilValue.Instance), null)))]);
        }

        if (TypeOf(items) is not { } found || ItemsOf(found.Type, "Seq") is not { } item) return null;
        return NotNil(item) switch
        {
            RecordStaticType record => FrameSchema.Columns(record),
            // A map of a shape may have more keys than the shape says.
            ShapeType shape => Opened(With(shape, e => e.Optional ? new(e.Key, TypeSubstitution.Union(e.Type, TypeExpr.Nil)) : e)),
            _ => null
        };
    }

    // The type of a column of the values, which are written out, or are what the code gives.
    private TypeExpr CellsOf(IEnumerable<SExprBase>? items, SExprBase? code)
    {
        if (items is null)
            return code is not null && TypeOf(code) is { } found && ItemsOf(found.Type, "Seq") is { } item ? Cell(item) : TypeExpr.Any;
        var missing = false;
        TypeExpr? joined = null;
        foreach (var value in items)
        {
            if (value is NilValue)
            {
                missing = true;
                continue;
            }

            if (TypeOf(value) is not { } found) return TypeExpr.Any;
            var cell = Cell(found.Type);
            joined = joined is null || joined.Equals(cell) ? cell
                : joined is NamedType { Name: "Int64" } && cell is NamedType { Name: "Double" or "Decimal" } ? cell
                : cell is NamedType { Name: "Int64" } && joined is NamedType { Name: "Double" or "Decimal" } ? joined
                : TypeExpr.Any;
        }

        return joined is null ? TypeExpr.Any
            : missing && !joined.Equals(TypeExpr.Any) ? new UnionType(joined, TypeExpr.Nil)
            : joined;
    }

    private static TypeExpr Cell(TypeExpr type) =>
        type is NamedType { Name: "Integer" or "Int32" or "Byte" } ? new NamedType("Int64") : type;

    // The columns that :types gives of what a file or a text holds, which may have others.
    private static ShapeType? Given(SExprBase[] args)
    {
        for (var i = 1; i + 1 < args.Length; i++)
        {
            if (args[i] is not KeywordValue { Name: "types" } || args[i + 1] is not MapValue types) continue;
            var columns = new List<ShapeEntry>();
            foreach (var (key, value) in types.Items.OrderBy(e => (e.Key.Position.Line, e.Key.Position.Column)))
                if (Name(key) is { } name && value is KeywordValue kind
                    && Enum.TryParse<FrameType>(kind.Name, ignoreCase: true, out var type))
                    columns.Add(new(name, type == FrameType.Any
                        ? TypeExpr.Any
                        : new UnionType(FrameSchema.Cells(type), TypeExpr.Nil)));
            return new ShapeType([.. columns]) { Open = true };
        }

        return null;
    }

    private static ShapeType? Appended(ShapeType first, ShapeType? second)
    {
        if (second is null) return null;
        TypeExpr Missing(TypeExpr type) => type.Equals(TypeExpr.Any) ? type : TypeSubstitution.Union(type, TypeExpr.Nil);
        var columns = first.Entries.Select(e => second.Entries.FirstOrDefault(o => o.Key == e.Key) is { } other
            ? e with { Type = Unify.Join(e.Type, other.Type) }
            : e with { Type = Missing(e.Type) }).ToList();
        columns.AddRange(second.Entries.Where(o => first.Entries.All(e => e.Key != o.Key))
            .Select(o => o with { Type = Missing(o.Type) }));
        return new ShapeType([.. columns]) { Open = first.Open || second.Open };
    }

    // The value that follows the keyword of an option, or null.
    private static SExprBase? Option(SExprBase[] args, string name)
    {
        for (var i = 0; i + 1 < args.Length; i++)
            if (args[i] is KeywordValue key && key.Name == name)
                return args[i + 1];
        return null;
    }

    private ShapeType? Joined(string verb, ShapeType? left, SExprBase[] rest, Inferred from)
    {
        if (rest.Length == 0) return null;
        var right = FrameOf(rest[0])?.Columns;
        var on = Option(rest, "on");
        var pairs = on switch
        {
            MapValue map => map.Items.Select(e => (Left: e.Key, Right: e.Value)).ToList(),
            VectorValue vector => vector.Items.Select(n => (Left: n, Right: n)).ToList(),
            null => null,
            _ => [(on, on)]
        };
        foreach (var (mine, theirs) in pairs ?? [])
        {
            if (Name(mine) is { } l) Column(verb, l, mine, left, from);
            if (Name(theirs) is { } r) Column(verb, r, theirs, right, from);
        }

        var how = Option(rest, "how") switch { null => "inner", KeywordValue way => way.Name, _ => null };
        if (how is "semi" or "anti") return left;
        if (left is null || right is null || how is null) return null;
        var suffix = Option(rest, "suffix") switch { null => "-right", StringValue text => text.Value, _ => null };
        // With no :on, the columns of the same name are matched.
        var keys = pairs is null
            ? left.Entries.Where(e => right.Entries.Any(o => o.Key == e.Key)).Select(e => (Left: e.Key, Right: e.Key)).ToList()
            : pairs.Select(p => (Left: Name(p.Left), Right: Name(p.Right))).Where(p => p.Left is not null && p.Right is not null)
                .Select(p => (Left: p.Left!, Right: p.Right!)).ToList();
        if (suffix is null || pairs is not null && keys.Count != pairs.Count) return null;

        TypeExpr Outer(TypeExpr type, bool nullable) =>
            nullable && !type.Equals(TypeExpr.Any) ? TypeSubstitution.Union(type, TypeExpr.Nil) : type;
        var columns = left.Entries.Select(e => keys.Any(k => k.Left == e.Key)
            ? e
            : e with { Type = Outer(e.Type, how is "right" or "full") }).ToList();
        foreach (var entry in right.Entries.Where(e => keys.All(k => k.Right != e.Key)))
        {
            var name = columns.Any(c => c.Key == entry.Key) ? entry.Key + suffix : entry.Key;
            columns.Add(new(name, Outer(entry.Type, how is "left" or "full")));
        }

        return new ShapeType([.. columns]) { Open = left.Open || right.Open };
    }

    private ShapeType? Longer(string verb, ShapeType? columns, SExprBase[] rest, Inferred from)
    {
        if (rest is not [VectorValue turned, ..]) return null;
        var names = Named(verb, [.. turned.Items], columns, from, out var computed);
        var name = Option(rest, "names-to") is { } n ? Name(n) : "name";
        var value = Option(rest, "values-to") is { } v ? Name(v) : "value";
        if (columns is null || computed || name is null || value is null) return null;
        var types = columns.Entries.Where(e => names.Contains(e.Key)).Select(e => e.Type).ToList();
        var held = types.Count == 0 ? TypeExpr.Any : types.Aggregate(Unify.Join);
        return new ShapeType([.. columns.Entries.Where(e => !names.Contains(e.Key)),
            new ShapeEntry(name, new NamedType("String")), new ShapeEntry(value, held)]) { Open = columns.Open };
    }

    // The columns that it makes are named by what is in one of the columns, so only those that are kept are known.
    private ShapeType? Wider(string verb, ShapeType? columns, SExprBase[] rest, Inferred from)
    {
        var turned = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in (string[])["names-from", "values-from"])
            if (Option(rest, option) is { } written && Name(written) is { } name)
            {
                Column(verb, name, written, columns, from);
                turned.Add(name);
            }

        return columns is null ? null
            : new ShapeType([.. columns.Entries.Where(e => !turned.Contains(e.Key))]) { Open = true };
    }

    private void Charted(string verb, SExprBase[] args)
    {
        if (args.Length == 0 || FrameOf(args[0]) is not { } frame) return;
        var named = (string[])["x", "y", "series"];
        foreach (var option in named)
            if (Option(args, option) is { } written && Name(written) is { } name)
                Column("f/" + verb, name, written, frame.Columns, frame.Found);
        if (verb == "histogram" && args.Length > 1 && Name(args[1]) is { } column)
            Column("f/" + verb, column, args[1], frame.Columns, frame.Found);
    }

    private static Inferred? Held(string verb, ShapeType columns, SExprBase[] rest, Inferred from)
    {
        if (verb == "row") return new(TypeSubstitution.Union(columns, TypeExpr.Nil), At: from.At);
        var written = verb == "column" ? rest.FirstOrDefault() : rest.ElementAtOrDefault(1);
        if (written is null || Name(written) is not { } name
            || columns.Entries.FirstOrDefault(e => e.Key == name) is not { } entry || entry.Type.Equals(TypeExpr.Any))
            return null;
        return new(verb == "column" ? new NamedType("Vector", entry.Type) : entry.Type,
            $"the column :{name} is {entry.Type}", from.At);
    }
}
