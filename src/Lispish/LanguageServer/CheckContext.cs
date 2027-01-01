namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // One check of one text: what has been read of it, which the reading fills in and the rules are run against. What is
    // found is listed in the order that it is read in.
    private sealed partial class CheckContext(Server server, FileInfo file, string text, SourceLists lists, Syntax syntax,
        Dictionary<int, SymbolResolver.Use> byStart, SymbolResolver resolver, Spans opaque, ProgramNames names,
        List<Finding> findings, HashSet<(TextRange, string, string)> seen, bool strict)
    {
        // The names whose types say more than the value written beside them.
        private readonly HashSet<int> _obvious = [];
        private readonly TextIndex _index = new(text);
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

        // So that what is static of Evaluator can be named here, as it can in Server.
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
        public TypeSource Types => _typeSource;
        public Dictionary<int, DeclaredParameter> DeclaredAt => _declaredAt;
        public Dictionary<string, (ClosureValue Closure, bool Macro)?> Callees => _callees;
        public Inference Inference { get; private set; } = null!;

        // What is written to raise, which is not judged.
        public Spans Thrown { get; private set; } = null!;

        // Code that holds no values to judge. A verb that is a macro takes code, but one that is a function takes values like
        // any other.
        public Spans Skipped { get; private set; } = null!;

        // What the file declares and binds, which is all that a question about a type needs.
        public void Read()
        {
            _constraints = server.JudgingConstraints(file, text, lists);
            Inference = new Inference(_typeSource) { Reassigned = _reassigned, Strict = strict };
            ReadDefinitions();
            SetUpTypeSource();
            Bind();
        }

        // What only the rules need.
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

        // Reads a written type for what is wrong with it that reading it in passing does not say: an intersection that
        // nothing can be, and anything at all with a computed type.
        public void Judge(SExprBase written, bool computed)
        {
            try
            {
                TypeSyntax.Read(written, Named(file, lists, quiet: !computed));
            }
            catch (EvalException error) when (error.IsImpossibleType)
            {
                Emit(error.Diagnostic, error.Position, error.Detail, "bad-form");
            }
            catch (EvalException error) when (computed)
            {
                Report(error);
            }
            catch (EvalException)
            {
                // Said by the form's own check.
            }
        }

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
