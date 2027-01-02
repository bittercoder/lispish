namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // A place where a name is given for a type that says what it holds.
    private sealed record PassedUse(string Function, string Subject, NamedType Type, Symbol Given);

    // One check of one text: what has been read of it, which the reading fills in and the rules are run against.
    private sealed partial class CheckContext(Server server, FileInfo file, string text, SourceLists lists, Syntax syntax,
        Dictionary<int, SymbolResolver.Use> byStart, SymbolResolver resolver, Spans opaque, ProgramNames names,
        List<Finding> findings, HashSet<(TextRange, string, string)> seen, Judgements judgements)
    {
        // The first type that each name which has none of its own was passed as, by where the name is declared.
        public Dictionary<int, PassedUse> PassedAs { get; } = [];

        // The class that each defclass of the file extends, or null for none.
        private readonly Dictionary<string, string?> _extends = new(StringComparer.Ordinal);

        // The names whose types say more than the value written beside them.
        private readonly HashSet<int> _obvious = [];
        private readonly TextIndex _index = new(text);
        // The functions that have not been read, and the calls of each by where it starts.
        private readonly Spans _functions = new();
        private readonly Dictionary<int, System.Collections.Generic.List<SymbolResolver.Call>> _unread = [];
        private IReadOnlyDictionary<string, Constraint> _constraints = new Dictionary<string, Constraint>();
        private readonly Dictionary<string, Dictionary<string, TypeExpr>> _programs = [];
        private readonly Dictionary<int, DeclaredParameter> _declaredAt = [];
        // What set! holds the parameters of methods and members to, by where each is declared.
        private readonly Dictionary<int, (DeclaredParameter Declared, bool TakesNil)> _assignedAt = [];
        private readonly Dictionary<int, TypeExpr> _parametersAt = [];
        // The properties and fields of each class of the file, as set! holds them.
        private readonly Dictionary<string, Dictionary<string, (DeclaredParameter Declared, bool TakesNil)>> _classes =
            new(StringComparer.Ordinal);
        // The classes of the names that are an object of one, by where each is declared.
        private readonly Dictionary<int, string> _instances = [];
        private readonly Dictionary<int, string> _selfClasses = [];
        // The type written on a parameter, by where it is declared. A class is not a type that _declaredAt can hold.
        private readonly Dictionary<int, string> _writtenAt = [];
        // The properties that a subclass in the file declares, by the class it extends.
        private readonly HashSet<(string, string)> _redeclared = [];
        // The types of the properties and fields that the first parameter of a member has, by where it is declared.
        private readonly Dictionary<int, IReadOnlyDictionary<string, TypeExpr>> _selves = [];
        // Where each such name can be written before a dot, which the resolver does not follow to its declaration.
        private readonly System.Collections.Generic.List<(TextRange Member, string Name, int Declaration)> _chains = [];
        private readonly HashSet<string> _reassigned = new(resolver.Calls
            .Where(c => c.Form is { Count: > 1, First: Symbol { Name: "set!" } } && c.Form[1] is Symbol)
            .Select(c => ((Symbol)c.Form[1]).Name));

        private (HashSet<int> Declarations, HashSet<string> Unresolved)? _assigned;

        // Where set! writes to: the one place that declares each target, or only its name where there is not one.
        private (HashSet<int> Declarations, HashSet<string> Unresolved) Assignments
        {
            get
            {
                if (_assigned is { } read) return read;
                var found = (Declarations: new HashSet<int>(), Unresolved: new HashSet<string>(StringComparer.Ordinal));
                foreach (var call in resolver.Calls)
                {
                    if (call.Form is not { Count: > 1, First: Symbol { Name: "set!" } } || call.Form[1] is not Symbol target)
                        continue;
                    if (OnlyDeclaration(target) is { } at) found.Declarations.Add(at);
                    else found.Unresolved.Add(target.Name);
                }

                return (_assigned = found).Value;
            }
        }

        // Whether set! writes to what a name means where it is written, and not to another by the same spelling.
        public bool IsAssigned(Symbol symbol) =>
            _reassigned.Contains(symbol.Name)
            && (Assignments.Unresolved.Contains(symbol.Name)
                || OnlyDeclaration(symbol) is not { } at || Assignments.Declarations.Contains(at));

        private readonly Dictionary<string, CallSignature?> _libraries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CallSignature?> _made = new(StringComparer.Ordinal);
        private HashSet<string>? _members;

        private readonly Dictionary<string, (ClosureValue Closure, bool Macro)?> _callees = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string, List)?> _tests = new(StringComparer.Ordinal);
        private readonly TypeSource _typeSource = new();
        private readonly Dictionary<string, DeclaredType?> _called = new(StringComparer.Ordinal);

        // Lets Evaluator's static members be named here, as they can in Server.
        private Evaluator Evaluator => server.Evaluator;

        public Server Server => server;
        public FileInfo File => file;
        public string Text => text;
        public SourceLists Lists => lists;
        public Syntax Syntax => syntax;
        public Dictionary<int, SymbolResolver.Use> ByStart => byStart;
        public SymbolResolver Resolver => resolver;
        public List<Finding> Findings => findings;
        public HashSet<(TextRange, string, string)> Seen => seen;
        public Spans Opaque => opaque;
        public Judgements Judgements => judgements;
        public Policy Policy => judgements.Policy;
        public ProgramNames Names => names;
        public TextIndex Index => _index;
        public HashSet<string> Reassigned => _reassigned;
        public TypeSource TypeSource => _typeSource;
        public Dictionary<int, DeclaredParameter> DeclaredAt => _declaredAt;
        public Dictionary<int, (DeclaredParameter Declared, bool TakesNil)> AssignedAt => _assignedAt;
        public Inference Inference { get; private set; } = null!;

        // What is written to raise, which is not judged.
        public Spans Thrown { get; private set; } = null!;

        // Code that holds no values to judge. A verb that is a macro takes code, but one that is a function takes values like
        // any other.
        public Spans Skipped { get; private set; } = null!;
        public Spans Servers { get; private set; } = null!;

        // What the file declares and binds, which is all that a question about a type needs.
        public void Read(bool asking = false)
        {
            _constraints = server.JudgingConstraints(file, text, lists);
            judgements.Conversions = server.JudgingConversions(file);
            Inference = new Inference(_typeSource)
            {
                Conversions = judgements.Conversions,
                IsAssigned = IsAssigned,
                IsAssignedAt = at => Assignments.Declarations.Contains(at) && !_typedSetLocals.Contains(at),
                TakesExpectedAny = Policy.Asks(Question.UnknownValue)
            };
            if (!asking) ReportMissingConversions();
            var calls = asking ? SetFunctionsAside() : resolver.Calls;
            ReadDefinitions(calls);
            SetUpTypeSource();
            Bind(calls);
        }

        // A question is of one place, so a function is read only once something in it is asked about. Gives the calls to
        // read now.
        private IReadOnlyList<SymbolResolver.Call> SetFunctionsAside()
        {
            foreach (var node in syntax.Top)
                if (node is { Head: { } head } && DefinitionHeads.IsDefn(Evaluator.Unprefixed(text[head.Start..head.End])))
                    _functions.Add(new TextRange(node.Start, node.End));

            var now = new System.Collections.Generic.List<SymbolResolver.Call>();
            foreach (var call in resolver.Calls)
            {
                // A cell is typed by every write to it, wherever that is.
                if (!call.Form.Position.IsKnown || FunctionAround(_index.Offset(call.Form.Position)) is not { } start
                    || call.Form is { Count: >= 2, First: Symbol { Name: var name } } && CellUses.Contains(name))
                    now.Add(call);
                else if (_unread.TryGetValue(start, out var calls)) calls.Add(call);
                else _unread[start] = [call];
            }

            return now;
        }

        private int? FunctionAround(int offset) => _functions.Around(new TextRange(offset, offset))?.Start;

        private void Need(int offset)
        {
            if (_unread.Count == 0 || FunctionAround(offset) is not { } start || !_unread.Remove(start, out var calls)) return;
            ReadDefinitions(calls);
            Bind(calls);
        }

        public void Need(SExprBase code)
        {
            if (code.Position.IsKnown) Need(_index.Offset(code.Position));
        }

        public void Prepare()
        {
            Thrown = server.ExpectedToThrow(file, text, syntax);
            Servers = new Spans(syntax.Top.Where(n => n.Head is { } head && Word(text, head) == "defserver")
                .Select(n => new TextRange(n.Start, n.End)));
            Skipped = new Spans(Forms(text, syntax.Top, w => NotCalls.Contains(w) && !MemberForms.Contains(w))
                .Concat(FrameVerbs(file, text, syntax.Top, name => LibraryOnce(name) is not null)));
        }

        public void NoteWorked(Dictionary<int, TypeExpr> worked)
        {
            foreach (var (declaration, type) in Inference.Bound())
                if (!_obvious.Contains(declaration) && !type.Equals(TypeExpr.Any)) worked[declaration] = type;
        }

        private Constraint? ConstraintNamed(string name) => _constraints.GetValueOrDefault(name);

        public void Emit(Diagnostic diagnostic, SourcePosition position, string detail, string code, int normal = Error,
            DocumentFix[]? fixes = null)
        {
            if (server.SeverityOf(code, normal) is not (> 0 and var severity)) return;
            var found = Diagnostics.From(text, diagnostic, position, detail, severity, code);
            if (fixes is { Length: > 0 }) found = found with { Fixes = [.. found.Fixes, .. fixes] };
            if (seen.Add((found.Range, found.Message, code))) findings.Add(found);
        }

        // An error that was made elsewhere says what it is by its title.
        public void Report(EvalException error) => Report(error,
            ToldByTitle.FirstOrDefault(q => error.Diagnostic.Title == Evaluator.TitleOf(q), Question.NeverFits));

        private static readonly Question[] ToldByTitle = [Question.MayBeNil, Question.NilFromLookup, Question.OtherChoice];

        public void Report(EvalException error, Question raised) =>
            Emit(error.Diagnostic, error.Position, error.Detail, CodeOf(raised), fixes: Widening(error));

        // A fix that writes the wider type, where the declared one is in this text as it is spelled here.
        private DocumentFix[] Widening(EvalException error)
        {
            if (error.Widen is not var (at, subject, was, now) || !at.IsKnown) return [];
            var start = _index.Offset(at);
            if (start < 0 || start + was.Length > text.Length || !text.AsSpan(start, was.Length).SequenceEqual(was)) return [];
            var title = subject == ":returns" ? $"Declare :returns {now}" : $"Declare {subject} as {now}";
            return [new DocumentFix(title, Confidence.Suggestion, [(start, start + was.Length, now)])];
        }

        public static string CodeOf(Question raised) => raised switch
        {
            Question.MayBeNil => "may-be-nil",
            Question.NilFromLookup => "nil-lookup",
            Question.OtherChoice or Question.BroaderType => "other-case",
            _ => "wrong-type"
        };

        private void Spelled(Symbol written, string spelled)
        {
            var start = _index.Offset(written.Position);
            var range = new TextRange(start, start + written.Name.Length);
            var message = $"write {spelled} for {written.Name}, which is C#'s name for it";
            if (server.SeverityOf("type-spelling", Warning) is not (> 0 and var severity) || !seen.Add((range, message, "type-spelling"))) return;
            findings.Add(new Finding(range, severity, "type-spelling", message)
            {
                Fixes = [new DocumentFix($"Write {spelled}", Confidence.Certain, [(range.Start, range.End, spelled)])]
            });
        }
    }
}
