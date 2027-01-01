namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // One check of one text: what has been read of it, which the reading fills in and the rules are run against.
    private sealed partial class CheckContext(Server server, FileInfo file, string text, SourceLists lists, Syntax syntax,
        Dictionary<int, SymbolResolver.Use> byStart, SymbolResolver resolver, Spans opaque, ProgramNames names,
        List<Finding> findings, HashSet<(TextRange, string, string)> seen, bool strict)
    {
        // The names whose types say more than the value written beside them.
        private readonly HashSet<int> _obvious = [];
        private readonly TextIndex _index = new(text);
        // Where each function that has not been read starts and ends.
        private readonly SortedList<int, int> _aside = [];
        private IReadOnlyDictionary<string, Constraint> _constraints = new Dictionary<string, Constraint>();
        private readonly Dictionary<string, Dictionary<string, TypeExpr>> _programs = [];
        private readonly Dictionary<int, DeclaredParameter> _declaredAt = [];
        private readonly Dictionary<int, TypeExpr> _parametersAt = [];
        // The types of the properties and fields that the first parameter of a member has, by where it is declared.
        private readonly Dictionary<int, IReadOnlyDictionary<string, TypeExpr>> _selves = [];
        // Where each such name can be written before a dot, which the resolver does not follow to its declaration.
        private readonly System.Collections.Generic.List<(TextRange Member, string Name, int Declaration)> _chains = [];
        private readonly HashSet<string> _reassigned = new(resolver.Calls
            .Where(c => c.Form is { Count: > 1, First: Symbol { Name: "set!" } } && c.Form[1] is Symbol)
            .Select(c => ((Symbol)c.Form[1]).Name));

        private readonly Dictionary<string, CallSignature?> _libraries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, CallSignature?> _made = new(StringComparer.Ordinal);
        private HashSet<string>? _members;

        private readonly Dictionary<string, (ClosureValue Closure, bool Macro)?> _callees = new(StringComparer.Ordinal);
        private readonly TypeSource _typeSource = new();
        private readonly Dictionary<string, RecordStaticType?> _called = new(StringComparer.Ordinal);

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
        public bool Strict => strict;
        public TextIndex Index => _index;
        public HashSet<string> Reassigned => _reassigned;
        public TypeSource TypeSource => _typeSource;
        public Dictionary<int, DeclaredParameter> DeclaredAt => _declaredAt;
        public Inference Inference { get; private set; } = null!;

        // What is written to raise, which is not judged.
        public Spans Thrown { get; private set; } = null!;

        // Code that holds no values to judge. A verb that is a macro takes code, but one that is a function takes values like
        // any other.
        public Spans Skipped { get; private set; } = null!;

        // What the file declares and binds, which is all that a question about a type needs.
        public void Read(bool asking = false)
        {
            _constraints = server.JudgingConstraints(file, text, lists);
            Inference = new Inference(_typeSource) { Reassigned = _reassigned, Strict = strict };
            if (asking) SetFunctionsAside();
            var calls = resolver.Calls.Where(c => !IsAside(c.Form)).ToList();
            ReadDefinitions(calls);
            SetUpTypeSource();
            Bind(calls);
        }

        // A question is of one place, so a function is read only once something in it is asked about.
        private void SetFunctionsAside()
        {
            foreach (var node in syntax.Top)
                if (node is { Head: { } head } && DefinitionHeads.IsDefn(Evaluator.Unprefixed(text[head.Start..head.End])))
                    _aside.Add(node.Start, node.End);
        }

        private bool IsAside(List form)
        {
            if (_aside.Count == 0 || !form.Position.IsKnown) return false;
            var at = _index.Offset(form.Position);
            // A cell is typed by every write to it, wherever that is.
            return AsideAround(at) is not null && !(form is { Count: >= 2, First: Symbol { Name: var name } } && CellUses.Contains(name));
        }

        private int? AsideAround(int offset)
        {
            var (low, high) = (0, _aside.Count);
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (_aside.GetKeyAtIndex(middle) <= offset) low = middle + 1;
                else high = middle;
            }

            return low > 0 && offset < _aside.GetValueAtIndex(low - 1) ? _aside.GetKeyAtIndex(low - 1) : null;
        }

        private void Need(int offset)
        {
            if (AsideAround(offset) is not { } start) return;
            var end = _aside[start];
            _aside.Remove(start);
            var calls = resolver.Calls.Where(c => c.Form.Position.IsKnown
                && _index.Offset(c.Form.Position) is var at && at >= start && at < end
                && !(c.Form is { Count: >= 2, First: Symbol { Name: var name } } && CellUses.Contains(name))).ToList();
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
            Skipped = new Spans(Forms(text, syntax.Top, w => NotCalls.Contains(w) && !MemberForms.Contains(w))
                .Concat(FrameVerbs(file, text, syntax.Top, name => LibraryOnce(name) is not null)));
        }

        public void NoteWorked(Dictionary<int, TypeExpr> worked)
        {
            foreach (var (declaration, type) in Inference.Bound())
                if (!_obvious.Contains(declaration) && !type.Equals(TypeExpr.Any)) worked[declaration] = type;
        }

        private Constraint? ConstraintNamed(string name) => _constraints.GetValueOrDefault(name);

        public void Emit(Diagnostic diagnostic, SourcePosition position, string detail, string code)
        {
            if (server.SeverityOf(code, Error) is not (> 0 and var severity)) return;
            var found = Diagnostics.From(text, diagnostic, position, detail, severity, code);
            if (seen.Add((found.Range, found.Message, code))) findings.Add(found);
        }

        public void Report(EvalException error) => Emit(error.Diagnostic, error.Position, error.Detail, "wrong-type");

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
