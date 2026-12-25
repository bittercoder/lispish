namespace Lispish.LanguageServer;

/// <summary>A stretch of text, as offsets: Start is the first character and End is just after the last.</summary>
internal readonly record struct TextRange(int Start, int End);

/// <summary>What a written name stands for: a name in code, the name of a member of a class, or a type.</summary>
internal enum UseKind { Code, Member, Type }

/// <summary>One writing of a name, and whether it is the writing that introduces the name.</summary>
internal sealed record Occurrence(TextRange Range, bool IsDeclaration);

/// <summary>
/// Everything that a name under the cursor means: all the places it is written, and where it comes from. A local name
/// (a parameter or a let, catch, using or inner define name) is only the places that its own scope sees; a global one
/// is every place written where no local of that name is in scope.
/// </summary>
/// <param name="Name">The name as written.</param>
/// <param name="IsLocal">Whether the name is a local one.</param>
/// <param name="Declaration">
/// Where the name is introduced: the binding of a local, or the first top-level definition of a global. Null for a name that
/// nothing in the document defines, such as a built-in.
/// </param>
/// <param name="Occurrences">Every writing, in the order written, with the declaration among them.</param>
internal sealed record Resolution(string Name, bool IsLocal, Occurrence? Declaration, IReadOnlyList<Occurrence> Occurrences);

/// <summary>
/// Works out which writing of a name means which binding, by walking a parsed document with the scopes that each form
/// makes. Parse a document once with <see cref="TryCreate"/>, then ask about any number of offsets.
/// </summary>
internal sealed class SymbolResolver
{
    private sealed class Binding(string name, TextRange declaration)
    {
        public string Name { get; } = name;
        public TextRange Declaration { get; } = declaration;
        public bool IsParameter { get; set; }
    }

    /// <summary>One writing of a name for tools that colour it: where, whether it is a local, a parameter, or a declaration.</summary>
    internal readonly record struct Use(TextRange Range, string Name, bool IsLocal, bool IsParameter, bool IsDeclaration, UseKind Kind = UseKind.Code);

    private readonly record struct Written(TextRange Range, string Name, Binding? Binding, bool IsDeclaration, UseKind Kind = UseKind.Code);

    /// <summary>A written <c>Type:Member</c>, which is not a binding: where it is, and the two parts of it.</summary>
    internal readonly record struct Qualified(TextRange Range, string Type, string Member);

    private readonly List<Written> _written = [];
    private readonly List<Qualified> _qualified = [];

    /// <summary>Every <c>Type:Member</c> written as code, in the order written.</summary>
    public IReadOnlyList<Qualified> QualifiedNames => _qualified;

    private readonly HashSet<int> _patternHeads = [];

    /// <summary>Whether the name starting at an offset is the head of a pattern, such as long or a defpattern.</summary>
    public bool IsPatternHead(int start) => _patternHeads.Contains(start);

    private readonly HashSet<int> _notCalls = [];

    /// <summary>Whether the list starting at an offset is a pattern, or the after of a receive, rather than a call.</summary>
    public bool IsNotACall(int start) => _notCalls.Contains(start);

    private SymbolResolver()
    {
    }

    /// <summary>A resolver for a document, or null if the text does not parse.</summary>
    public static SymbolResolver? TryCreate(string text)
    {
        IReadOnlyList<SExprBase> forms;
        try
        {
            forms = Parser.ParseAll(text);
        }
        catch (ParseException)
        {
            return null;
        }

        var resolver = new SymbolResolver();
        new Walker(text, new TextIndex(text), resolver._written, resolver._qualified, resolver._patternHeads,
                resolver._notCalls)
            .WalkTopLevel(forms);
        resolver._qualified.Sort((a, b) => a.Range.Start.CompareTo(b.Range.Start));
        resolver._written.Sort((a, b) => a.Range.Start.CompareTo(b.Range.Start));
        return resolver;
    }

    /// <summary>What the name at an offset (or ending there) means, or null if there is no name.</summary>
    public Resolution? Resolve(int offset)
    {
        var at = _written.FindIndex(w => w.Range.Start <= offset && offset <= w.Range.End);
        if (at < 0) return null;
        var target = _written[at];
        var same = target.Binding is { } binding
            ? _written.Where(w => w.Binding == binding)
            : _written.Where(w => w.Binding is null && w.Name == target.Name);
        var occurrences = same.Select(w => new Occurrence(w.Range, w.IsDeclaration)).ToList();
        return new Resolution(target.Name, target.Binding is not null, occurrences.FirstOrDefault(o => o.IsDeclaration), occurrences);
    }

    /// <summary>Every name written as code, in the order written.</summary>
    public IEnumerable<Use> Uses =>
        _written.Select(w => new Use(w.Range, w.Name, w.Binding is not null, w.Binding is { IsParameter: true }, w.IsDeclaration, w.Kind));

    /// <summary>Where each local that is declared and never used is, leaving out parameters.</summary>
    public IEnumerable<(TextRange Range, string Name)> UnusedLocals() =>
        _written.Where(w => w.IsDeclaration && w.Binding is { IsParameter: false } binding
                && !_written.Any(o => o.Binding == binding && !o.IsDeclaration))
            .Select(w => (w.Range, w.Name));

    /// <summary>Every place a name is written as a global, wherever no local of that name is in scope.</summary>
    public IReadOnlyList<Occurrence> Globals(string name) =>
        [.. _written.Where(w => w.Binding is null && w.Name == name).Select(w => new Occurrence(w.Range, w.IsDeclaration))];

    private sealed class Scope(Scope? parent)
    {
        private readonly Dictionary<string, Binding> _names = [];

        public void Add(Binding binding) => _names[binding.Name] = binding;

        public Binding? Find(string name) => _names.TryGetValue(name, out var found) ? found : parent?.Find(name);
    }

    private sealed class Walker(string text, TextIndex index, List<Written> written, List<Qualified> qualified,
        HashSet<int> patternHeads, HashSet<int> notCalls)
    {
        // Definitions made in a body ahead of where they are written, so that the body can use them earlier.
        private readonly HashSet<int> _hoisted = [];

        public void WalkTopLevel(IEnumerable<SExprBase> forms)
        {
            var scope = new Scope(null);
            foreach (var form in forms) Walk(form, scope, top: true);
        }

        // ---- names

        private TextRange? RangeOf(Symbol symbol)
        {
            if (symbol.Package is not null || symbol.Name.Contains(':') || symbol.Name == "&" || !symbol.Position.IsKnown)
                return null;
            var start = index.Offset(symbol.Position);
            var end = start;
            while (end < text.Length && !Highlighter.EndsName(text, end)) end++;
            return end - start == symbol.Name.Length && string.CompareOrdinal(text, start, symbol.Name, 0, end - start) == 0
                ? new TextRange(start, end)
                : null;
        }

        private void Reference(SExprBase node, Scope scope, UseKind kind = UseKind.Code)
        {
            if (node is Symbol { Package: not null } member && member.Position.IsKnown)
            {
                var start = index.Offset(member.Position);
                var length = member.Package!.Length + 1 + member.Name.Length;
                if (start + length <= text.Length && string.CompareOrdinal(text, start, member.Package + ":" + member.Name, 0, length) == 0)
                    qualified.Add(new Qualified(new TextRange(start, start + length), member.Package, member.Name));
                return;
            }

            if (node is not Symbol symbol || RangeOf(symbol) is not { } range) return;
            written.Add(new Written(range, symbol.Name, scope.Find(symbol.Name), false, kind));
        }

        // A match pattern: a name binds, (or pattern...) tries each, (case pattern...) or (Type pattern) names a case or a
        // type, and anything else, such as a number or :else, is a value. (? test pattern...), (app function pattern),
        // (== value) and (dict key pattern...) hold expressions that are evaluated where the match is, not patterns.
        private void Pattern(SExprBase node, Scope scope, Scope clause)
        {
            if (node is List { IsEmpty: false }) NotACall(node);
            switch (node)
            {
                case Symbol { Name: "&" }: break;
                case Symbol: Declare(node, clause); break;
                case List { IsEmpty: false, First: Symbol { Name: "quote" } }: break;
                case List { IsEmpty: false, First: Symbol { Name: "?" or "==" } } list:
                    // The first item is evaluated, and only the rest are patterns.
                    if (list.Rest.Any()) Walk(list.Rest.First(), scope, top: false);
                    foreach (var part in list.Rest.Skip(1)) Pattern(part, scope, clause);
                    break;
                case List { IsEmpty: false, First: Symbol { Name: "app" } } list:
                    if (list.Rest.Any()) Walk(list.Rest.First(), scope, top: false);
                    foreach (var part in list.Rest.Skip(1)) Pattern(part, scope, clause);
                    break;
                case List { IsEmpty: false, First: Symbol { Name: "dict" } } list:
                    // Keys are values, and each is followed by its pattern.
                    var position = 0;
                    foreach (var part in list.Rest)
                    {
                        if (position++ % 2 == 0) Walk(part, scope, top: false);
                        else Pattern(part, scope, clause);
                    }

                    break;
                case List { IsEmpty: false } list:
                    if (list.First is Symbol { Package: null } pattern && RangeOf(pattern) is { } range)
                        patternHeads.Add(range.Start);
                    Reference(list.First, scope);
                    foreach (var part in list.Rest) Pattern(part, scope, clause);
                    break;
                default: Walk(node, scope, top: false); break;
            }
        }

        private void NotACall(SExprBase list)
        {
            if (list.Position.IsKnown) notCalls.Add(index.Offset(list.Position));
        }

        private void Declare(SExprBase node, Scope scope, bool parameter = false)
        {
            if (node is not Symbol symbol || RangeOf(symbol) is not { } range) return;
            var binding = new Binding(symbol.Name, range) { IsParameter = parameter };
            scope.Add(binding);
            written.Add(new Written(range, symbol.Name, binding, true));
        }

        // A name that a top-level form defines for the whole document.
        private void DeclareGlobal(SExprBase node, bool declaration)
        {
            if (node is Symbol symbol && RangeOf(symbol) is { } range)
                written.Add(new Written(range, symbol.Name, null, declaration));
        }

        // Parameters, which are all the names in them: (a b), a, or (a (b c) & more) for a macro.
        private void DeclareAll(SExprBase parameters, Scope scope)
        {
            switch (parameters)
            {
                case Symbol: Declare(parameters, scope, parameter: true); break;
                case List list:
                    foreach (var item in list) DeclareAll(item, scope);
                    break;
            }
        }

        // Typed parameters, where each is a name or (name Type), with the types as references from outside.
        private void DeclareTyped(SExprBase parameters, Scope scope, Scope outside)
        {
            if (parameters is not List list) return;
            foreach (var parameter in list)
            {
                if (parameter is List { IsEmpty: false } pair)
                {
                    Declare(pair.First, scope, parameter: true);
                    foreach (var type in pair.Rest) Reference(type, outside, UseKind.Type);
                }
                else Declare(parameter, scope, parameter: true);
            }
        }

        // ---- walking

        private void WalkAll(IEnumerable<SExprBase> forms, Scope scope)
        {
            foreach (var form in forms) Walk(form, scope, top: false);
        }

        // Forms that share a scope, in which a define can be used from anywhere.
        private void WalkBody(SExprBase[] items, int from, Scope scope)
        {
            for (var i = from; i < items.Length; i++)
                if (items[i] is List { Count: >= 2 } list && list.First is Symbol { Name: "define" or "define-async", Package: null }
                    && (list.ElementAt(1) is List { IsEmpty: false } signature ? signature.First : list.ElementAt(1)) is Symbol name
                    && RangeOf(name) is not null)
                {
                    Declare(name, scope);
                    _hoisted.Add(index.Offset(name.Position));
                }

            for (var i = from; i < items.Length; i++) Walk(items[i], scope, top: false);
        }

        private void Walk(SExprBase node, Scope scope, bool top)
        {
            switch (node)
            {
                case Symbol: Reference(node, scope); return;
                case List { IsEmpty: false } list:
                    var items = list.ToArray();
                    if (items[0] is Symbol { Package: null } head && scope.Find(head.Name) is null
                        && Special(head.Name, items, scope, top))
                        return;
                    WalkAll(items, scope);
                    return;
            }
        }

        // Walks a form that makes bindings or is not code, returning false for one that is not special after all.
        private bool Special(string head, SExprBase[] items, Scope scope, bool top)
        {
            var count = items.Length;
            switch (head)
            {
                case "quote":
                    Reference(items[0], scope);
                    return true;
                case "quasiquote":
                    Reference(items[0], scope);
                    foreach (var item in items.Skip(1)) Unquoted(item, scope);
                    return true;
                case "lambda" or "async-lambda" when count >= 2:
                    Reference(items[0], scope);
                    Function(items[1], items, 2, scope);
                    return true;
                case "=>" when count >= 2:
                    Reference(items[0], scope);
                    Function(items[1], items, 2, scope);
                    return true;
                case "define" or "define-async" when count >= 2:
                    Reference(items[0], scope);
                    Define(items, scope, top);
                    return true;
                case "defmacro" or "defpattern" when count >= 3:
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    Function(items[2], items, 3, scope);
                    return true;
                case "defmethod" when count >= 3:
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: false);
                    var inner = new Scope(scope);
                    DeclareTyped(items[2], inner, scope);
                    WalkBody(items, 3, inner);
                    return true;
                case "definterface" when count >= 2:
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    InterfaceMembers(items.Skip(2), scope);
                    return true;
                case "defgeneric" or "defrecord" or "defexception" or "defprotocol" when count >= 2:
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    return true;
                case "defunion" when count >= 2:
                    // The union and each of its cases are defined for the whole document; their fields are data.
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    foreach (var item in items.Skip(2))
                    {
                        // (:members ...) is written as a class's members are, and :struct is no case.
                        if (item is List { IsEmpty: false, First: KeywordValue { Name: "members" } } members)
                            Members(members.Skip(1), scope);
                        else if (item is List { IsEmpty: false } union)
                            DeclareGlobal(union.First, declaration: top);
                    }

                    return true;
                case "match" when count >= 2:
                    Reference(items[0], scope);
                    Walk(items[1], scope, top: false);
                    PatternClauses(items, 2, count, scope);
                    return true;
                case "receive":
                    Reference(items[0], scope);
                    Receive(items, scope);
                    return true;
                case "select":
                    Reference(items[0], scope);
                    foreach (var item in items.Skip(1)) SelectClause(item, scope);
                    return true;
                case "defserver" when count >= 2:
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    foreach (var item in items.Skip(2)) ServerClause(item, scope);
                    return true;
                case "flow" or "pipeline" when count >= 2:
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    if (head == "pipeline") Pipeline(items, 2, scope);
                    else
                    {
                        var ids = NodeIds(items);
                        foreach (var item in items.Skip(2)) FlowClause(item, ids, scope);
                    }

                    return true;
                case "defstage" when count >= 2:
                    // What :args, :fn-arg and :opts are given is data; the rest of the entry is evaluated.
                    Reference(items[0], scope);
                    for (var i = 2; i + 1 < count; i += 2)
                        if (items[i] is not KeywordValue { Name: "args" or "fn-arg" or "opts" })
                            Walk(items[i + 1], scope, top: false);
                    return true;
                case "defendpoints" when count >= 2:
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    foreach (var item in items.Skip(2)) Endpoint(item, scope);
                    return true;
                case "defclass" when count >= 2:
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    Members(items.Skip(2), scope);
                    return true;
                case "reify":
                    Reference(items[0], scope);
                    Members(items.Skip(1), scope);
                    return true;
                case "let" or "using" when count >= 2 && items[1] is List bindings:
                    Reference(items[0], scope);
                    var body = Pairs(bindings, scope, selfCalling: head == "let");
                    WalkBody(items, 2, body);
                    return true;
                case "if-let" or "when-let" when count >= 2 && items[1] is List { Count: 2 } pair:
                    Reference(items[0], scope);
                    Walk(pair.ElementAt(1), scope, top: false);
                    var named = new Scope(scope);
                    Declare(pair.First, named);
                    if (head == "when-let") WalkBody(items, 2, named);
                    else
                    {
                        if (count > 2) Walk(items[2], named, top: false);
                        WalkAll(items.Skip(3), scope);
                    }

                    return true;
                case "doseq" or "dotimes" or "doseq-chan" when count >= 2 && items[1] is List { Count: 2 } loop:
                    Reference(items[0], scope);
                    Walk(loop.ElementAt(1), scope, top: false);
                    var each = new Scope(scope);
                    Declare(loop.First, each);
                    WalkBody(items, 2, each);
                    return true;
                case "case" when count >= 2:
                    // (case x value result... default): the values are data, never evaluated.
                    Reference(items[0], scope);
                    Walk(items[1], scope, top: false);
                    for (var i = 2; i < count; i += 2)
                    {
                        if (i + 1 < count) Walk(items[i + 1], scope, top: false);
                        else Walk(items[i], scope, top: false);
                    }

                    return true;
                case "raise-event" when count >= 3:
                    // (raise-event object Event argument...): the event is a member, not a name in scope.
                    Reference(items[0], scope);
                    Walk(items[1], scope, top: false);
                    Reference(items[2], scope, UseKind.Member);
                    WalkAll(items.Skip(3), scope);
                    return true;
                case "try":
                    Reference(items[0], scope);
                    foreach (var item in items.Skip(1)) Clause(item, scope);
                    return true;
                case "extend" when count >= 3:
                    Reference(items[0], scope);
                    Walk(items[1], scope, top: false);
                    Walk(items[2], scope, top: false);
                    foreach (var item in items.Skip(3))
                    {
                        if (item is List { Count: >= 2 } method) MethodBody(method.ToArray(), 0, 1, 2, scope, headKind: UseKind.Code);
                    }

                    return true;
                default:
                    return false;
            }
        }

        // Pattern, an optional :when guard, and a result, over and over.
        private void PatternClauses(SExprBase[] items, int from, int to, Scope scope)
        {
            for (var i = from; i < to;)
            {
                var clause = new Scope(scope);
                Pattern(items[i], scope, clause);
                var guarded = i + 3 < to && items[i + 1] is KeywordValue { Name: "when" };
                if (guarded) Walk(items[i + 2], clause, top: false);
                var result = guarded ? i + 3 : i + 1;
                if (result < to) Walk(items[result], clause, top: false);
                i = result + 1;
            }
        }

        // The clauses of match, and then perhaps (after milliseconds body...).
        private void Receive(SExprBase[] items, Scope scope)
        {
            var end = items.Length;
            if ((end - 1) % 2 == 1 && items[end - 1] is List { IsEmpty: false, First: Symbol { Name: "after" } } after)
            {
                NotACall(after);
                WalkAll(after.Rest, scope);
                end--;
            }

            PatternClauses(items, 1, end, scope);
        }

        // (test binding body...) or (:default body...). What has another shape is walked as any code is.
        private void SelectClause(SExprBase item, Scope scope)
        {
            var parts = item is List list ? list.ToArray() : [];
            if (parts is [KeywordValue { Name: "default" }, ..]) WalkBody(parts, 1, new Scope(scope));
            else if (parts.Length >= 2 && (parts[1] is Symbol || parts[1] is List names && names.All(n => n is Symbol)))
            {
                Walk(parts[0], scope, top: false);
                var inner = new Scope(scope);
                DeclareAll(parts[1], inner);
                WalkBody(parts, 2, inner);
            }
            else Walk(item, scope, top: false);
        }

        // The word that starts a clause of a server names nothing.
        private void ServerClause(SExprBase item, Scope scope)
        {
            if (item is not List { Count: >= 2 } list || list.First is not Symbol { Name: var kind }) return;
            var parts = list.ToArray();
            var inner = new Scope(scope);
            switch (kind)
            {
                case "init":
                    DeclareAll(parts[1], inner);
                    WalkBody(parts, 2, inner);
                    break;
                case "call" or "tell" or "info" when parts.Length >= 3:
                    Pattern(parts[1], scope, inner);
                    // The state is declared as a parameter is, as a clause need not look at it.
                    DeclareAll(parts[2], inner);
                    WalkBody(parts, 3, inner);
                    break;
                case "terminate" when parts.Length >= 3:
                    DeclareAll(parts[1], inner);
                    DeclareAll(parts[2], inner);
                    WalkBody(parts, 3, inner);
                    break;
            }
        }

        // The ids of a flow's nodes, those written and those given to a step of a pipeline with :id.
        private static HashSet<string> NodeIds(SExprBase[] items)
        {
            var ids = new HashSet<string>();
            foreach (var clause in items.Skip(2).OfType<List>().Where(c => !c.IsEmpty))
            {
                if (clause.First is not Symbol { Name: var head }) continue;
                if (head != "pipeline") ids.Add(head);
                else
                    foreach (var step in clause.Rest.OfType<List>())
                    {
                        var parts = step.ToArray();
                        for (var i = 0; i + 1 < parts.Length; i++)
                            if (parts[i] is KeywordValue { Name: "id" } && parts[i + 1] is Symbol id) ids.Add(id.Name);
                    }
            }

            return ids;
        }

        // The source and the steps of a pipeline, all evaluated, but for the node that :in names.
        private void Pipeline(SExprBase[] items, int from, Scope scope)
        {
            if (from < items.Length && items[from] is KeywordValue { Name: "in" }) from += 2;
            WalkAll(items.Skip(from), scope);
        }

        // Node ids and the words that start clauses name nothing; what they are given is evaluated.
        private void FlowClause(SExprBase item, HashSet<string> ids, Scope scope)
        {
            if (item is not List { Count: >= 2, First: Symbol { Name: var head } } list) return;
            var parts = list.ToArray();
            switch (head)
            {
                case "pipeline":
                    Pipeline(parts, 1, scope);
                    break;
                case "defaults" or "on-error":
                    for (var i = head == "defaults" ? 1 : 2; i + 1 < parts.Length; i += 2)
                    {
                        // The node that dead letters go to may be named bare.
                        if (parts[i] is KeywordValue { Name: "dead-letter" } && parts[i + 1] is Symbol to
                            && ids.Contains(to.Name))
                            continue;
                        Walk(parts[i + 1], scope, top: false);
                    }

                    break;
                default:
                    // (id descriptor :in ref...), with a docstring before the descriptor perhaps.
                    var descriptor = parts[1] is StringValue ? 2 : 1;
                    if (descriptor < parts.Length) Walk(parts[descriptor], scope, top: false);
                    break;
            }
        }

        // (verb route (parameter...) [ReturnType] [(:attributes ...)] body...); an option starts with a keyword.
        private void Endpoint(SExprBase item, Scope scope)
        {
            if (item is not List { Count: >= 3, First: Symbol } list) return;
            var parts = list.ToArray();
            var inner = new Scope(scope);
            DeclareTyped(parts[2], inner, scope);
            var body = 3;
            // A lone symbol is what the endpoint gives, not its type.
            if (parts.Length > 4 && parts[3] is Symbol) Reference(parts[body++], scope, UseKind.Type);
            if (body < parts.Length && parts[body] is List { IsEmpty: false, First: KeywordValue { Name: "attributes" } })
                body++;
            WalkBody(parts, body, inner);
        }

        private void Function(SExprBase parameters, SExprBase[] items, int body, Scope scope)
        {
            var inner = new Scope(scope);
            DeclareAll(parameters, inner);
            WalkBody(items, body, inner);
        }

        private void Define(SExprBase[] items, Scope scope, bool top)
        {
            var target = items[1] is List { IsEmpty: false } signature ? signature.First : items[1];
            if (top) DeclareGlobal(target, declaration: true);
            else if (!(target is Symbol name && RangeOf(name) is { } range && _hoisted.Contains(range.Start)))
                Declare(target, scope);

            if (items[1] is List { IsEmpty: false } function)
            {
                var inner = new Scope(scope);
                foreach (var parameter in function.Rest) DeclareAll(parameter, inner);
                WalkBody(items, 2, inner);
            }
            else WalkAll(items.Skip(2), scope);
        }

        // (name value ...), each name bound for what follows. A function sees its own name, to call itself.
        private Scope Pairs(List bindings, Scope scope, bool selfCalling)
        {
            var items = bindings.ToArray();
            for (var i = 0; i + 1 < items.Length; i += 2)
            {
                var isFunction = selfCalling && items[i + 1] is List { IsEmpty: false, First: Symbol { Name: "lambda" or "async-lambda" } };
                var next = new Scope(scope);
                if (isFunction)
                {
                    Declare(items[i], next);
                    Walk(items[i + 1], next, top: false);
                }
                else
                {
                    Walk(items[i + 1], scope, top: false);
                    Declare(items[i], next);
                }

                scope = next;
            }

            return items.Length == 0 ? new Scope(scope) : scope;
        }

        private void Clause(SExprBase item, Scope scope)
        {
            if (item is List { Count: >= 3, First: Symbol { Name: "catch", Package: null } } clause && scope.Find("catch") is null)
            {
                var parts = clause.ToArray();
                Reference(parts[0], scope);
                Walk(parts[1], scope, top: false);
                var inner = new Scope(scope);
                Declare(parts[2], inner);
                WalkBody(parts, 3, inner);
            }
            else Walk(item, scope, top: false);
        }

        // Inside a quasiquote only what is unquoted is code.
        private void Unquoted(SExprBase template, Scope scope)
        {
            if (template is not List { IsEmpty: false } list) return;
            if (list is { Count: 2, First: Symbol { Name: "unquote" or "unquote-splicing", Package: null } })
                Walk(list.ElementAt(1), scope, top: false);
            else
                foreach (var item in list) Unquoted(item, scope);
        }

        // ---- the members of a class or reify

        private void Members(IEnumerable<SExprBase> members, Scope scope)
        {
            foreach (var member in members)
            {
                if (member is not List { IsEmpty: false } list) continue;
                var items = list.ToArray();
                switch ((items[0] as Symbol)?.Name)
                {
                    // (method Name (this (name Type)...) ReturnType body...)
                    case "method" when items.Length >= 3:
                        MethodBody(items, 0, 2, 4, scope, typeAt: 3);
                        break;
                    // (constructor (this (name Type)...) body...)
                    case "constructor" when items.Length >= 2:
                        MethodBody(items, 0, 1, 2, scope);
                        break;
                    // (static Name ((name Type)...) ReturnType body...)
                    case "static" when items.Length >= 3:
                        MethodBody(items, 0, 2, 4, scope, typeAt: 3);
                        break;
                    case "property" or "event":
                        foreach (var accessor in items.Skip(2))
                            if (accessor is List { Count: >= 2, First: Symbol { Name: "get" or "set" or "init" or "add" or "remove" } } a)
                                MethodBody(a.ToArray(), 0, 1, 2, scope);
                        break;
                    default:
                        // :implements and :extends hold more members; any other list is a method written as (Name (this ...) body...).
                        if (items[0] is KeywordValue { Name: "args" }) WalkAll(items.Skip(1), scope);
                        else if (items[0] is KeywordValue) Members(items.Skip(1), scope);
                        else if (items.Length >= 2 && items[1] is List) MethodBody(items, 0, 1, 2, scope);
                        break;
                }
            }
        }

        // The members of a definterface: (Name (this (name Type)...) ReturnType body...) as well as property, event and static.
        private void InterfaceMembers(IEnumerable<SExprBase> members, Scope scope)
        {
            foreach (var member in members)
            {
                if (member is not List { IsEmpty: false } list) continue;
                var items = list.ToArray();
                switch ((items[0] as Symbol)?.Name)
                {
                    case "static" when items.Length >= 3:
                        MethodBody(items, 0, 2, 4, scope, typeAt: 3);
                        break;
                    case "property" or "event":
                        foreach (var accessor in items.Skip(2))
                            if (accessor is List { Count: >= 2, First: Symbol { Name: "get" or "set" or "init" or "add" or "remove" } } a)
                                MethodBody(a.ToArray(), 0, 1, 2, scope);
                        break;
                    default:
                        if (items[0] is KeywordValue) break;
                        if (items.Length >= 3 && items[1] is List) MethodBody(items, 0, 1, 3, scope, typeAt: 2);
                        break;
                }
            }
        }

        private void MethodBody(SExprBase[] items, int head, int parameters, int body, Scope scope, int typeAt = -1,
            UseKind headKind = UseKind.Member)
        {
            Reference(items[head], scope, headKind);
            if (parameters >= items.Length) return;
            var inner = new Scope(scope);
            DeclareTyped(items[parameters], inner, scope);
            if (typeAt >= 0 && typeAt < items.Length) Reference(items[typeAt], scope, UseKind.Type);
            WalkBody(items, body, inner);
        }
    }
}
