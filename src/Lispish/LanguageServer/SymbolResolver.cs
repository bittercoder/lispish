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
    private readonly Dictionary<int, (string Name, Binding? Binding)> _chainRoots = [];

    /// <summary>Every <c>Type:Member</c> written as code, in the order written.</summary>
    public IReadOnlyList<Qualified> QualifiedNames => _qualified;

    private readonly HashSet<int> _patternHeads = [];

    /// <summary>Whether the name starting at an offset is the head of a pattern, such as long or a defpattern.</summary>
    public bool IsPatternHead(int start) => _patternHeads.Contains(start);

    private readonly Dictionary<int, string> _extendMembers = [];

    /// <summary>
    /// For the name of a method in an extend, which need not be in scope, the protocol as the extend writes it; null for
    /// any other offset.
    /// </summary>
    public string? ExtendedProtocol(int start) => _extendMembers.GetValueOrDefault(start);

    private readonly HashSet<int> _typeOperands = [];

    /// <summary>Whether the name at an offset is written where a form takes a type, as in (expect T x).</summary>
    public bool IsTypeOperand(int start) => _typeOperands.Contains(start);

    private readonly HashSet<int> _notCalls = [];

    /// <summary>Whether the list starting at an offset is a pattern, or the after of a receive, rather than a call.</summary>
    public bool IsNotACall(int start) => _notCalls.Contains(start);

    private readonly List<TextRange> _clauseWords = [];

    /// <summary>The words that start the clauses of a host's forms, which name nothing.</summary>
    public IReadOnlyList<TextRange> ClauseWords => _clauseWords;

    private readonly HashSet<int> _data = [];

    /// <summary>Whether the list starting at an offset is data of a host's form, and so is never run.</summary>
    public bool IsData(int start) => _data.Contains(start);

    /// <summary>Whether there is any such list.</summary>
    public bool HasData => _data.Count > 0;

    /// <summary>
    /// A list that stands where code does, with what is known of its place: that its first name is a local, that it is a
    /// step of a threading macro, which has a part that is not written, and that an await in it would not be waited for.
    /// </summary>
    internal readonly record struct Call(List Form, bool HeadIsLocal, bool IsStep, bool CanWait);

    private readonly List<Call> _calls = [];

    /// <summary>
    /// Every list that stands where code does, outer ones first. Data, patterns, clauses and the lists that hold the names
    /// of a form are left out.
    /// </summary>
    public IReadOnlyList<Call> Calls => _calls;

    private SymbolResolver()
    {
    }

    /// <summary>A resolver for a document, or null if the text does not parse.</summary>
    /// <param name="forms">The forms there are, where a host has added to the language's.</param>
    /// <param name="imported">The type aliases that the files which the text requires give it.</param>
    public static SymbolResolver? TryCreate(string text, FormRegistry? forms = null, IEnumerable<string>? imported = null)
    {
        var registry = forms ?? Evaluator.CoreForms;
        IReadOnlyList<SExprBase> parsed;
        try
        {
            parsed = Parser.ParseAll(text);
        }
        catch (ParseException)
        {
            return null;
        }

        var resolver = new SymbolResolver();
        // What the program defines by a name is what the name means, not a host's form of it.
        var index = new TextIndex(text);
        var seen = new FormsInText(registry, () => Defining.Names(parsed), () => MacroShapes.Declared(parsed));
        var aliases = parsed.OfType<List>().SelectMany(TypeAliases.In).Select(a => a.Name.Name)
            .Concat(imported ?? []).ToHashSet();
        // As a program runs, a value with an alias's name is what a dot after the name reads.
        var values = parsed.OfType<List>()
            .Where(f => f is { Count: >= 2, First: Symbol { Name: var head } } && (head == "defonce" || DefinitionHeads.IsDefinition(head)))
            .Select(f => f[1] is List { IsEmpty: false } signature ? signature.First : f[1])
            .OfType<Symbol>().Select(s => s.Name).ToHashSet();
        new Walker(text, index, resolver._written, resolver._qualified, resolver._chainRoots, resolver._patternHeads, resolver._typeOperands,
                resolver._notCalls, resolver._clauseWords, resolver._data, resolver._calls, registry, seen, aliases, values,
                Walker.TypesNamedBy(parsed.OfType<List>()), resolver._extendMembers)
            .WalkTopLevel(parsed);
        resolver._qualified.Sort((a, b) => a.Range.Start.CompareTo(b.Range.Start));
        resolver._written.Sort((a, b) => a.Range.Start.CompareTo(b.Range.Start));
        return resolver;
    }

    private Dictionary<int, int>? _starts;
    private ILookup<object, Written>? _bound;

    /// <summary>What the name at an offset (or ending there) means, or null if there is no name.</summary>
    public Resolution? Resolve(int offset)
    {
        // Indexed, as checks ask this of each name.
        _starts ??= _written.Select((w, i) => (w.Range.Start, i)).GroupBy(p => p.Start).ToDictionary(g => g.Key, g => g.First().i);
        var at = _starts.TryGetValue(offset, out var hit) ? hit : _written.FindIndex(w => w.Range.Start <= offset && offset <= w.Range.End);
        if (at < 0) return null;
        var target = _written[at];
        return Of(target.Name, target.Binding);
    }

    /// <summary>The resolution of the name that a chain such as <c>x.Length</c>, written at an offset, starts from.</summary>
    public Resolution? ResolveChainRoot(int offset, string name) =>
        _chainRoots.TryGetValue(offset, out var root) && root.Name == name ? Of(root.Name, root.Binding) : null;

    private Resolution Of(string name, Binding? binding)
    {
        _bound ??= _written.ToLookup(w => w.Binding is { } own ? own : (object)w.Name);
        var occurrences = _bound[binding is { } own ? own : name].Select(w => new Occurrence(w.Range, w.IsDeclaration)).ToList();
        return new Resolution(name, binding is not null, occurrences.FirstOrDefault(o => o.IsDeclaration), occurrences);
    }

    /// <summary>Every name written as code, in the order written.</summary>
    public IEnumerable<Use> Uses =>
        _written.Select(w => new Use(w.Range, w.Name, w.Binding is not null, w.Binding is { IsParameter: true }, w.IsDeclaration, w.Kind));

    /// <summary>
    /// Where each local is declared that has a use, other than its declaration, at one of the places asked about.
    /// </summary>
    public HashSet<TextRange> LocalsUsed(Func<TextRange, bool> at)
    {
        var used = _written.Where(w => !w.IsDeclaration && w.Binding is not null && at(w.Range))
            .Select(w => w.Binding!).ToHashSet();
        return [.. _written.Where(w => w.IsDeclaration && w.Binding is { } binding && used.Contains(binding)).Select(w => w.Range)];
    }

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

        public bool IsRoot => parent is null;

        public void Add(Binding binding) => _names[binding.Name] = binding;

        public Binding? Find(string name) => _names.TryGetValue(name, out var found) ? found : parent?.Find(name);
    }

    private sealed class Walker(string text, TextIndex index, List<Written> written, List<Qualified> qualified,
        Dictionary<int, (string Name, Binding? Binding)> chainRoots,
        HashSet<int> patternHeads, HashSet<int> typeOperands, HashSet<int> notCalls, List<TextRange> clauseWords, HashSet<int> onlyData,
        List<Call> calls,
        FormRegistry forms,
        FormsInText seen,
        HashSet<string> aliases,
        HashSet<string> values,
        HashSet<string> types,
        Dictionary<int, string> extendMembers)
    {
        // Definitions made in a body ahead of where they are written, so that the body can use them earlier.
        private readonly HashSet<int> _hoisted = [];

        // What holds of where the walk is, for the lists that are recorded as calls. Within data nothing is.
        private bool _canWait = true;
        private int _data;
        private readonly HashSet<SExprBase> _asData = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<SExprBase> _steps = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<SExprBase> _groups = new(ReferenceEqualityComparer.Instance);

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
            // The } that closes a map or set is not yet told from the name before it by EndsName.
            while (end < text.Length && !Highlighter.EndsName(text, end) && text[end] is not ('{' or '}')) end++;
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
                {
                    qualified.Add(new Qualified(new TextRange(start, start + length), member.Package, member.Name));
                    AliasesIn(member.Package + ":" + member.Name, start, scope);
                }

                return;
            }

            if (node is not Symbol symbol || RangeOf(symbol) is not { } range) return;
            // Such as Alias.Member or List<Alias>, which write an alias without being one.
            if (!aliases.Contains(symbol.Name) && scope.Find(symbol.Name) is null && AliasesIn(symbol.Name, range.Start, scope))
                return;
            var binding = scope.Find(symbol.Name);
            written.Add(new Written(range, symbol.Name, binding, false, kind));
            // A chain such as x.Length reads x, whose declaration says what it is read from.
            var name = symbol.Name.TrimStart('?');
            if (binding is null && name.IndexOf('.') is > 0 and var dot)
            {
                var root = name[..dot].TrimEnd('?');
                chainRoots[range.Start] = (root, scope.Find(root));
            }
        }

        // Writes down the type aliases in a name: at its start, before a dot or a colon, and among its type arguments,
        // but not a member's own name, which is what follows a colon.
        private bool AliasesIn(string name, int start, Scope scope)
        {
            if (aliases.Count == 0) return false;
            var found = false;
            for (var from = 0; from < name.Length;)
            {
                var end = from;
                while (end < name.Length && name[end] is not ('<' or '>' or ',' or ':')) end++;
                if (end > from && (from == 0 || name[from - 1] != ':'))
                {
                    var part = name[from..end];
                    var dot = part.IndexOf('.');
                    var alias = aliases.Contains(part) ? part : dot > 0 && aliases.Contains(part[..dot]) ? part[..dot] : null;
                    var read = from == 0 && alias is not null && alias.Length < part.Length
                        && end == name.Length && (scope.Find(alias) is not null || values.Contains(alias));
                    if (alias is not null && !read)
                    {
                        var range = new TextRange(start + from, start + from + alias.Length);
                        written.Add(new Written(range, alias, null, false, UseKind.Type));
                        found = true;
                    }
                }

                from = end + 1;
            }

            return found;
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
                case VectorValue vector:
                    foreach (var part in vector.Items) Pattern(part, scope, clause);
                    break;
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

        private void NotACall(SExprBase written)
        {
            if (written.Position.IsKnown) notCalls.Add(index.Offset(written.Position));
        }

        private void NoCallsIn(SExprBase data)
        {
            if (data is not List { IsEmpty: false } list) return;
            NotACall(list);
            foreach (var item in list) NoCallsIn(item);
        }

        private void Declare(SExprBase node, Scope scope, bool parameter = false)
        {
            // The arguments of #() are bound where no name is written.
            if (node is Symbol { Position.IsKnown: false, Name: ['%', ..] } argument)
                scope.Add(new Binding(argument.Name, default) { IsParameter = true });
            if (node is not Symbol symbol || RangeOf(symbol) is not { } range) return;
            var binding = new Binding(symbol.Name, range) { IsParameter = parameter };
            scope.Add(binding);
            written.Add(new Written(range, symbol.Name, binding, true));
        }

        // A name that a top-level form defines for the whole document.
        private void DeclareGlobal(SExprBase node, bool declaration)
        {
            if (node is Symbol symbol && (declaration ? GenericName.Bare(symbol) : symbol) is var named && RangeOf(named) is { } range)
                written.Add(new Written(range, named.Name, null, declaration));
        }

        // Parameters, which are all the names in them: (a b), a, or (a (b c) & more) for a macro.
        private void DeclareAll(SExprBase parameters, Scope scope)
        {
            switch (parameters)
            {
                case Symbol: Declare(parameters, scope, parameter: true); break;
                case List annotated when TypeSyntax.IsAnnotated(annotated):
                    DeclareAll(Unannotated(annotated, scope), scope);
                    break;
                case List list:
                    foreach (var item in list) DeclareAll(item, scope);
                    break;
                case VectorValue vector:
                    foreach (var item in vector.Items) DeclareAll(item, scope);
                    break;
                case MapValue map:
                    foreach (var name in Destructuring.Names(map)) Declare(name, scope, parameter: true);
                    break;
            }
        }

        // The parameter of (name :type T), with the names in the type as references from outside; anything else as it is.
        private SExprBase Unannotated(SExprBase written, Scope outside)
        {
            if (written is not List annotated || !TypeSyntax.IsAnnotated(annotated)) return written;
            var items = annotated.ToArray();
            if (TypeSyntax.IsTypeKeyword(items[^1])) return items[0];
            var (parameter, type) = TypeSyntax.Split(annotated);
            TypeReferences(type, outside);
            for (var i = TypeSyntax.TypeAt(items) + 2; i + 1 < items.Length; i += 2) OptionReferences(items[i], items[i + 1], outside);
            return parameter;
        }

        // A filter and a converter are code, and the types of :rejects and :accepts are types.
        private void OptionReferences(SExprBase option, SExprBase value, Scope outside)
        {
            switch (option)
            {
                case KeywordValue { Name: "filter" } when value is Symbol or List:
                    Walk(value, outside, top: false);
                    break;
                case KeywordValue { Name: "rejects" }:
                    foreach (var type in value is Symbol one ? [one] : BindingList.Items(value)?.ToArray() ?? [])
                        TypeReferences(type, outside);
                    break;
                case KeywordValue { Name: "accepts" }:
                    foreach (var each in value is List single ? [single] : BindingList.Items(value)?.ToArray() ?? [])
                        if (each is List { Count: 4 } conversion)
                        {
                            TypeReferences(conversion[1], outside);
                            Walk(conversion[3], outside, top: false);
                        }
                    break;
            }
        }

        private void TypeReferences(SExprBase type, Scope outside)
        {
            if (type is Symbol) Reference(type, outside, UseKind.Type);
            if (type is not List { IsEmpty: false, First: Symbol { Name: var head } } list) return;
            // The test of a where is code; all else in a type names types.
            var parts = list.Rest.ToArray();
            for (var i = 0; i < parts.Length; i++)
                if (head == "where" && i == 1) Walk(parts[i], outside, top: false);
                else TypeReferences(parts[i], outside);
        }

        private void NoteTypeOperand(Symbol name)
        {
            if (name.Position.IsKnown) typeOperands.Add(index.Offset(name.Position));
        }

        // A type written as a part of a form, as in (expect (one-of :a :b) x), where no list is a call.
        private void TypeOperand(SExprBase type, Scope scope)
        {
            switch (type)
            {
                // A name is checked as any other is, but for the one type word that names nothing else.
                case Symbol symbol:
                    NoteTypeOperand(symbol);
                    Reference(type, scope, symbol.Name == "object" ? UseKind.Type : UseKind.Code);
                    break;
                case VectorValue vector:
                    foreach (var item in vector.Items) TypeOperand(item, scope);
                    break;
                case MapValue map:
                    foreach (var pair in map.Items) TypeOperand(pair.Value, scope);
                    break;
                case List { IsEmpty: false, First: Symbol head } list:
                    if (!TypeSyntax.Operators.Contains(head.Name))
                    {
                        NoteTypeOperand(head);
                        Reference(head, scope);
                    }
                    var parts = list.Rest.ToArray();
                    for (var i = 0; i < parts.Length; i++)
                        if (head.Name == "where" && i == 1) Walk(parts[i], scope, top: false);
                        else TypeOperand(parts[i], scope);
                    break;
                default:
                    Walk(type, scope, top: false);
                    break;
            }
        }

        // Typed parameters, where each is a name or (name Type), with the types as references from outside.
        private void DeclareTyped(SExprBase parameters, Scope scope, Scope outside)
        {
            if (BindingList.Items(parameters) is not { } list) return;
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
                if (items[i] is List { Count: >= 2 } list && list.First is Symbol { Package: null } definer
                    && DefinitionHeads.IsDefinition(Evaluator.Unprefixed(definer.Name))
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
                case VectorValue vector:
                    NotACall(vector);
                    WalkAll(vector.Items, scope);
                    return;
                case SetValue set: WalkAll(set.Items, scope); return;
                case MapValue map: WalkAll(map.Items.SelectMany(p => new[] { p.Key, p.Value }), scope); return;
                // A declaration names .NET's types and members, none of which is a name of the program's.
                case List { IsEmpty: false, First: Symbol { Package: null, Name: "declare-dotnet" } head } declaration
                    when scope.Find(head.Name) is null:
                    if (_data == 0 && declaration.Position.IsKnown) Record(declaration, scope);
                    Reference(head, scope);
                    return;
                case List { IsEmpty: false } list:
                    var canWait = _canWait;
                    var data = _asData.Contains(list);
                    if (data) _data++;
                    else if (_data == 0 && list.Position.IsKnown && !_groups.Contains(list)) Record(list, scope);
                    WalkList(list, scope, top);
                    if (data) _data--;
                    _canWait = canWait;
                    return;
            }
        }

        private void Record(List list, Scope scope)
        {
            var head = list.First as Symbol;
            var local = head is { Package: null } && scope.Find(head.Name) is not null;
            var step = _steps.Contains(list);
            calls.Add(new Call(list, local, step, _canWait));
            if (head is { Package: null } && !local) Within(Evaluator.Unprefixed(head.Name), head.Name, list, step);
        }

        // What a form says of the lists written in it: which are data, which are steps, and whether they can wait.
        private void Within(string name, string written, List list, bool step)
        {
            var own = seen.IsOwn(written);
            if (own && seen.Find(written) is not { FromMacro: true }) return;
            var items = list.ToArray();
            _canWait = own ? _canWait : name switch
            {
                "=>" or "lazy-seq" or "defmethod" or "defmacro" or "extend" => false,
                "go" or "go-loop" => true,
                _ when DefinitionHeads.IsAsync(name) => true,
                _ when DefinitionHeads.IsLambda(name) || DefinitionHeads.IsDefn(name) => false,
                _ when DefinitionHeads.IsDefine(name) && items.Length >= 2 && items[1] is List
                    && !TypeSyntax.IsTypedDef(name, items[1]) => false,
                _ => _canWait
            };

            // The steps of a threading macro are written without what is threaded into them. In one that is itself a
            // step, what is written first is a step too.
            if (name is "->" or "->>" or "doto")
                for (var i = step ? 1 : 2; i < items.Length; i++) _steps.Add(items[i]);

            // A form that is all names, or that reads its arguments as they are written.
            if (name is "require" or "import" or "module" or "needs" or "reflect")
                foreach (var item in items.Skip(1)) _asData.Add(item);
            else if (seen.Find(written) is { } form)
            {
                // A macro of the program's may put an argument where it can wait, as go does.
                if (form.FromMacro && !MacroShapes.IsLibrary(written)) _canWait = true;
                DataParts(PartWalk.Of(list, form));
            }
        }

        private void DataParts(PartWalk parts)
        {
            foreach (var item in parts)
            {
                if (item.TryGroup(out var members))
                {
                    _groups.Add(item.Code);
                    DataParts(members);
                }
                else if (item.Part != PartMatcher.Beyond && item.Part.Special != PartSpecial.Template
                         && (item.Part.Role is PartRole.Data or PartRole.Binds || item.Part.Defined is not null
                             || item.Part.Special == PartSpecial.NameList))
                    _asData.Add(item.Code);
            }
        }

        private void WalkList(List list, Scope scope, bool top)
        {
            if (MetaClause.IsClause(list))
            {
                MetaEntries(list, scope);
                return;
            }

            var items = list.ToArray();
            if (items[0] is Symbol { Package: null } head && scope.Find(head.Name) is null)
            {
                // Taken out before the form is read by its parts, which count from the name.
                if (head.Name is "defn" or "defn-async" or "def" or "defmacro" or "defrecord" or "defenum" or "defunion")
                {
                    var clauses = items.Skip(2).Take(items.Length > 3 ? 2 : 0).Where(MetaClause.IsClause).ToHashSet(ReferenceEqualityComparer.Instance);
                    foreach (var clause in clauses.Cast<SExprBase>()) Walk(clause, scope, top: false);
                    items = [.. items.Where(i => !clauses.Contains(i))];
                }

                // The words of a rule call nothing, and its other names are the parameters.
                if (DeclaredRules.IsDeclaration(list) && !seen.IsOwn("declare"))
                {
                    Reference(items[0], scope);
                    foreach (var rule in items.Skip(1).OfType<List>().Where(r => !r.IsEmpty))
                    {
                        NotACall(rule);
                        foreach (var named in rule.Rest.OfType<Symbol>()) Reference(named, scope);
                    }

                    return;
                }

                // What a macro declares of its shape is data, not a call.
                if (MacroShape.IsShapeDeclaration(list))
                {
                    NoCallsIn(list);
                    if (list.Position.IsKnown) onlyData.Add(index.Offset(list.Position));
                    return;
                }

                if (DeclaredRules.IsDeclaration(list)) items = [.. items.Where(i => !DeclaredRules.IsPure(i))];

                // A host's form of a name, or a macro's, is never one of those below, whatever it is called.
                var form = seen.Find(head.Name);
                // A record's members are written as a class's are, which its parts alone do not say.
                if (form is not null && !seen.IsOwn(head.Name) && Evaluator.Unprefixed(head.Name) == "defrecord"
                    && items is [.., List { IsEmpty: false, First: KeywordValue { Name: "members" } } members])
                {
                    ByParts(form, new List(items[..^1]) { Position = list.Position }, items[..^1], scope, top);
                    Members(members.Rest, scope);
                    return;
                }

                if (form is { ByPartsOnly: true })
                {
                    ByParts(form, list, items, scope, top);
                    return;
                }

                // A name that the text defines is the program's own, unless lisp/ is written.
                if (!seen.IsOwn(head.Name))
                {
                    if (Special(Evaluator.Unprefixed(head.Name), items, scope, top)) return;
                    if (form is { Scopes: true })
                    {
                        ByParts(form, list, items, scope, top);
                        return;
                    }
                }
            }

            WalkAll(items, scope);
        }

        // The entry of a key that the program declares is a call of it. A built-in key and a .NET attribute name nothing
        // that the text can show.
        private void MetaEntries(List clause, Scope scope)
        {
            foreach (var entry in clause.Rest)
                if (entry is List { IsEmpty: false, First: Symbol { Name: [var first, ..] name } }
                    && !char.IsUpper(first) && !name.Contains('.') && !Evaluator.IsBuiltInMetaKey(name))
                {
                    // Its arguments are written out, so a name among them is not looked up.
                    var call = (List)entry;
                    if (call.Position.IsKnown) Record(call, scope);
                    Reference(call.First, scope);
                }
        }

        private bool IsType(Symbol name) =>
            BuiltInType.Named(TypeSyntax.Canonical(name.Name)) is not null || DotNet.TryFindArgument(name.Name, out _)
            || aliases.Contains(name.Name) || types.Contains(name.Name);

        // The names that a file's imports and type definitions give to types.
        public static HashSet<string> TypesNamedBy(IEnumerable<List> forms)
        {
            var named = new HashSet<string>();
            foreach (var form in forms)
                switch (form.ToArray())
                {
                    case [Symbol { Name: "import" }, _, KeywordValue { Name: "as" }, Symbol alias]:
                        named.Add(alias.Name);
                        break;
                    case [Symbol { Name: "import" }, List { Count: >= 2 } group]:
                        named.UnionWith(group.Rest.OfType<Symbol>().Select(s => s.Name));
                        break;
                    case [Symbol { Name: "import" }, Symbol whole] when TypeAliases.OfType(whole.Name) is var (name, _):
                        named.Add(name);
                        break;
                    case [Symbol { Name: "defrecord" or "defclass" or "defunion" or "defunion-types" or "deftype" or "defenum" or "definterface" or "defexception" }, Symbol defined, ..]:
                        named.Add(GenericName.Bare(defined).Name);
                        break;
                }

            return named;
        }

        // Walks a form that makes bindings or is not code, returning false for one that is not special after all.
        private bool Special(string head, SExprBase[] items, Scope scope, bool top)
        {
            var count = items.Length;
            switch (head)
            {
                // The first part is a type, as is the second of fits?, so no list in one is a call.
                case "expect" or "matches?" or "explain" or "cast" or "as" when count == 3:
                case "fits?" when count == 3:
                case "values-of" when count == 2:
                    Reference(items[0], scope);
                    TypeOperand(items[1], scope);
                    if (head == "fits?") TypeOperand(items[2], scope);
                    else WalkAll(items.Skip(2), scope);
                    return true;
                // The types written first in (mutable-dict (long object) ...) are type names; anything else there is an entry.
                // Only one of them has to be known here, as the other may be a type of a file that is required.
                case "mutable-dict" when DictionaryTypes.Written(items) is var (key, value) && (IsType(key) || IsType(value)):
                    Reference(items[0], scope);
                    Reference(key, scope, IsType(key) ? UseKind.Type : UseKind.Code);
                    Reference(value, scope, IsType(value) ? UseKind.Type : UseKind.Code);
                    WalkAll(items.Skip(2), scope);
                    return true;
                // (typeof long) names a type as C# spells it, which is no value.
                case "typeof" when count == 2 && items[1] is Symbol:
                    Reference(items[0], scope);
                    Reference(items[1], scope, UseKind.Type);
                    return true;
                case "=>" when count >= 2:
                    Reference(items[0], scope);
                    Function(items[1], items, 2, scope);
                    return true;
                case var _ when DefinitionHeads.IsDefine(head) && count >= 2:
                    Reference(items[0], scope);
                    Define(items, scope, top);
                    return true;
                case var _ when DefinitionHeads.IsDefn(head) && count >= 2:
                    // (defn name [doc] [parameter...] body...).
                    Reference(items[0], scope);
                    DeclareName(items[1], scope, top);
                    var parameters = DefnLayout.ParametersAt(new List(items));
                    if (parameters < count) Function(items[parameters], items, parameters + 1, scope);
                    return true;
                case "import" when top && count == 4 && items[2] is KeywordValue { Name: "as" }:
                    Reference(items[0], scope);
                    Reference(items[1], scope);
                    DeclareGlobal(items[3], declaration: true);
                    return true;
                case "import" when top && count == 2 && items[1] is List { Count: >= 2 } types:
                    Reference(items[0], scope);
                    NotACall(types);
                    Reference(types.First, scope);
                    foreach (var type in types.Rest) DeclareGlobal(type, declaration: true);
                    return true;
                case "defpattern" when count >= 3:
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
                case "defexception" when count >= 3:
                    // (defexception Name [:base Type] (field...)), where a field is a name or (name Type).
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    if (count > 3 && items[2] is KeywordValue { Name: "base" }) Reference(items[3], scope, UseKind.Type);
                    if (BindingList.Items(items[^1]) is { } fields)
                        foreach (var field in fields)
                            if (field is List { Count: 2 } typed) Reference(typed[1], scope, UseKind.Type);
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
                case "defunion-types" when count >= 2:
                    // The union is a name for the document; what it is made of are types, and its members are code.
                    Reference(items[0], scope);
                    DeclareGlobal(items[1], declaration: top);
                    foreach (var item in items.Skip(2))
                    {
                        if (item is List { IsEmpty: false, First: KeywordValue { Name: "members" } } members)
                            Members(members.Skip(1), scope);
                        else if (item is Symbol type && IsType(type)) Reference(type, scope, UseKind.Type);
                        else Walk(item, scope, top: false);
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
                    // Written inside a form at the top, as in (def g (flow x ...)), it is still defined for the document.
                    DeclareName(items[1], scope, top || scope.IsRoot);
                    // A flow is often the value of the form it is in, so is not unused for want of its name.
                    if (!top && !scope.IsRoot) Reference(items[1], scope);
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
                case "extend" when count >= 3:
                    Reference(items[0], scope);
                    Walk(items[1], scope, top: false);
                    Walk(items[2], scope, top: false);
                    foreach (var item in items.Skip(3))
                    {
                        if (item is not List { Count: >= 2 } method) continue;
                        if (items[2] is Symbol protocol && method.First is Symbol name && RangeOf(name) is { } range)
                            extendMembers[range.Start] = protocol.Name;
                        MethodBody(method.ToArray(), 0, 1, 2, scope, headKind: UseKind.Code);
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
            else if (parts.Length >= 2 && (parts[1] is Symbol || BindingList.Items(parts[1]) is { } names && names.All(n => n is Symbol)))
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
                    var body = 3;
                    if (kind == "call" && parts.Length > 4 && parts[3] is KeywordValue { Name: "returns" })
                    {
                        TypeReferences(parts[4], scope);
                        body = 5;
                    }

                    WalkBody(parts, body, inner);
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

        // (verb route (parameter...) [ReturnType] [(:meta ...)] body...); an option starts with a keyword.
        private void Endpoint(SExprBase item, Scope scope)
        {
            if (item is not List { Count: >= 3, First: Symbol } list) return;
            var parts = list.ToArray();
            var inner = new Scope(scope);
            DeclareTyped(parts[2], inner, scope);
            var body = 3;
            // A lone symbol is what the endpoint gives, not its type.
            if (parts.Length > 4 && parts[3] is Symbol) Reference(parts[body++], scope, UseKind.Type);
            if (body < parts.Length && parts[body] is List { IsEmpty: false, First: KeywordValue { Name: "meta" } })
                body++;
            WalkBody(parts, body, inner);
        }

        private void Function(SExprBase parameters, SExprBase[] items, int body, Scope scope)
        {
            var inner = new Scope(scope);
            DeclareAll(parameters, inner);
            WalkBody(items, Returns(items, body, scope), inner);
        }

        // Past the ":returns T" of a body, which a doc may come before; the names in T are types, from outside.
        private int Returns(SExprBase[] items, int body, Scope outside)
        {
            var at = body < items.Length && items[body] is StringValue ? body + 1 : body;
            if (at + 1 >= items.Length || items[at] is not KeywordValue { Name: "returns" }) return body;
            TypeReferences(items[at + 1], outside);
            return at + 2;
        }

        private void DeclareName(SExprBase target, Scope scope, bool top)
        {
            if (top) DeclareGlobal(target, declaration: true);
            else if (!(target is Symbol name && RangeOf(name) is { } range && _hoisted.Contains(range.Start)))
                Declare(target is Symbol generic ? GenericName.Bare(generic) : target, scope);
        }

        private void Define(SExprBase[] items, Scope scope, bool top)
        {
            // (def (name :type T) value) names a value, not a function.
            var written = Unannotated(items[1], scope);
            var target = written is List { IsEmpty: false } signature ? signature.First : written;
            DeclareName(target, scope, top);

            if (written is List { IsEmpty: false } function)
            {
                var inner = new Scope(scope);
                foreach (var parameter in function.Rest) DeclareAll(parameter, inner);
                WalkBody(items, Returns(items, 2, scope), inner);
            }
            else WalkAll(items.Skip(2), scope);
        }

        // Inside a quasiquote only what is unquoted is code.
        private void Unquoted(SExprBase template, Scope scope)
        {
            if (template is not List { IsEmpty: false } list) return;
            if (list is { Count: 2, First: Symbol { Package: null } head }
                && Evaluator.Unprefixed(head.Name) is "unquote" or "unquote-splicing")
                Walk(list.ElementAt(1), scope, top: false);
            else
                foreach (var item in list) Unquoted(item, scope);
        }

        // ---- forms that are walked by their parts

        private void ByParts(Evaluator.SpecialForm form, List list, SExprBase[] items, Scope scope, bool top)
        {
            var parts = form.PartsOf(list);
            Reference(items[0], scope);
            Items(items, 1, PartMatcher.ForForm(parts), new Walked(scope, top, form.ByPartsOnly, form.Typing), scope);
        }

        // Where the form is written, which a value is evaluated in, and what of the form matters to all its parts.
        private readonly record struct Walked(Scope Around, bool Top, bool ByPartsOnly, ShapeTyping? Typing);

        // The items of a list from one on, matched against parts. It gives the scope with what they bind.
        private Scope Items(SExprBase[] items, int from, PartMatcher matcher, Walked form, Scope scope)
        {
            SExprBase? waiting = null; // a name that the next item does not see, unless it makes a function
            var canCallItself = false; // whether such a function sees it
            for (var i = from; i < items.Length; i++)
            {
                var item = items[i];
                var part = matcher.Next(item);
                if (part == PartMatcher.Beyond) continue;
                if (form.Typing is { Introduces.Count: > 0 } typing && typing.IsBody(part))
                {
                    scope = new Scope(scope);
                    foreach (var (introduced, _) in typing.Introduces) scope.Add(new Binding(introduced.Name, default));
                }

                if (part.BoundAfterNext)
                {
                    (waiting, canCallItself) = (item, !part.HiddenFromOwnValue);
                    continue;
                }

                var name = waiting;
                waiting = null;
                if (name is not null && canCallItself && MakesFunction(item, scope)) (scope, name) = (Bound(name, scope), null);

                // Consecutive items of a part that repeats are a body, in which a define can be used from anywhere.
                if (part is { Repeats: true, Role: PartRole.Code, Parts: null, Special: PartSpecial.None })
                {
                    var body = new List<SExprBase> { item };
                    var following = matcher;
                    while (i + 1 < items.Length && following.Next(items[i + 1]) == part)
                    {
                        matcher = following;
                        body.Add(items[++i]);
                    }

                    // A scope of its own only where the form made one, as a define in the body of a try is seen after it.
                    var within = part.IsDeferred || scope != form.Around ? new Scope(scope) : scope;
                    WalkBody([.. body], 0, within);
                }
                else scope = Item(item, part, form, scope);

                if (name is not null) scope = Bound(name, scope);
            }

            if (waiting is not null) scope = Bound(waiting, scope);
            return scope;
        }

        private Scope Item(SExprBase item, FormPart part, Walked form, Scope scope)
        {
            if (part.Defined is not null)
            {
                // What a host's form defines in a body is local to it, as what define names there is.
                if (form.ByPartsOnly && !form.Top) Declare(item, form.Around);
                else DeclareGlobal(item, declaration: form.Top);
                return scope;
            }

            if (part.Special == PartSpecial.NameList) return Names(item, part, scope);
            if (part.Role == PartRole.Binds) return Bound(item, scope);
            if (BindingList.Group(part, item) is { IsEmpty: false } list)
            {
                var (matcher, from) = PartMatcher.ForGroup(part);
                var inside = list.ToArray();
                NotACall(list);
                if (from == 1)
                {
                    // The word of a host's clause names nothing. That of the language's is coloured as a call is.
                    if (!form.ByPartsOnly) Reference(inside[0], scope);
                    else if (inside[0] is Symbol word && RangeOf(word) is { } range) clauseWords.Add(range);
                }

                var within = Items(inside, from, matcher, form, part.PassesOnBinds ? new Scope(scope) : scope);
                return part.PassesOnBinds ? within : scope;
            }

            // Nothing in a host's data is a call, however it is written.
            if (form.ByPartsOnly && part.Role == PartRole.Data)
            {
                NoCallsIn(item);
                if (item is List && item.Position.IsKnown) onlyData.Add(index.Offset(item.Position));
            }
            if (part.Special == PartSpecial.TypeName) Walk(item, scope, top: false);
            // A word where the language's form has a list, as in (using x 1), is most likely a name that is not one.
            else if (part.Parts is not null && !form.ByPartsOnly) Walk(item, scope, top: false);
            else if (part.Special == PartSpecial.Template) Unquoted(item, scope);
            else if (part.Role == PartRole.Code) Walk(item, scope, top: false);
            // A value is evaluated before the form is run, where it is written, but for those the language evaluates as
            // it comes to them.
            else if (part.Role == PartRole.Value) Walk(item, part.ByForm ? scope : form.Around, top: false);
            return scope;
        }

        // The scope with the name written here, or unchanged if no name is.
        private Scope Bound(SExprBase name, Scope scope)
        {
            var inner = new Scope(scope);
            if (Destructuring.IsPattern(name))
            {
                foreach (var written in Destructuring.Names(name)) Declare(written, inner);
                foreach (var fallback in Destructuring.Defaults(name)) Walk(fallback, scope, top: false);
            }
            else Declare(name, inner);
            return inner;
        }

        // A list of names, where (name default) may be written among parameters and then the default is code.
        private Scope Names(SExprBase names, FormPart part, Scope scope)
        {
            var inner = new Scope(scope);
            if (part.Parts is null || BindingList.Items(names) is not { } list) DeclareAll(names, inner);
            else
                foreach (var written in list)
                {
                    var each = Unannotated(written, scope);
                    if (each is List { IsEmpty: false } pair)
                    {
                        DeclareAll(pair.First, inner);
                        WalkAll(pair.Rest, inner);
                    }
                    else DeclareAll(each, inner);
                }

            return inner;
        }

        private bool MakesFunction(SExprBase value, Scope scope) =>
            value is List { IsEmpty: false, First: Symbol { Package: null } head } && scope.Find(head.Name) is null
            && !seen.IsOwn(head.Name) && forms.Find(head) is { MakesFunction: true };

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
                        MemberType(items, scope);
                        foreach (var accessor in items.Skip(2))
                            if (accessor is List { Count: >= 2, First: Symbol { Name: "get" or "set" or "init" or "add" or "remove" } } a)
                                MethodBody(a.ToArray(), 0, 1, 2, scope);
                        break;
                    case "field" when items.Length >= 3:
                        MemberType(items, scope);
                        break;
                    default:
                        // :implements and :extends hold more members; any other list is a method written as (Name (this ...) body...).
                        if (items[0] is KeywordValue { Name: "args" }) WalkAll(items.Skip(1), scope);
                        else if (items[0] is KeywordValue { Name: "implements" or "extends" } && items.Length >= 2)
                        {
                            // The type may be written in a list of its own.
                            Reference(items[1] is List { Count: 1 } wrapped ? wrapped.First : items[1], scope, UseKind.Type);
                            Members(items.Skip(2), scope);
                        }
                        else if (items[0] is KeywordValue) Members(items.Skip(1), scope);
                        else if (items.Length >= 2 && BindingList.Items(items[1]) is not null) MethodBody(items, 0, 1, 2, scope);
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
                        MemberType(items, scope);
                        foreach (var accessor in items.Skip(2))
                            if (accessor is List { Count: >= 2, First: Symbol { Name: "get" or "set" or "init" or "add" or "remove" } } a)
                                MethodBody(a.ToArray(), 0, 1, 2, scope);
                        break;
                    default:
                        if (items[0] is KeywordValue { Name: "extends" })
                            foreach (var type in items.Skip(1)) Reference(type, scope, UseKind.Type);
                        if (items[0] is KeywordValue) break;
                        if (items.Length >= 3 && BindingList.Items(items[1]) is not null) MethodBody(items, 0, 1, 3, scope, typeAt: 2);
                        break;
                }
            }
        }

        // The type of a field, property or event, which follows its name.
        private void MemberType(SExprBase[] items, Scope scope)
        {
            if (items.Length >= 3 && items[2] is Symbol { Name: not ("get" or "set" or "init" or "add" or "remove") } type)
                Reference(type, scope, UseKind.Type);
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
