namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // One kind of thing that is wrong with the types of a file, which reports what it finds to the check.
    private abstract partial class CheckRule(CheckContext context)
    {
        protected CheckContext Context => context;

        // Lets Evaluator's static members be named here, as they can in Server.
        protected Evaluator Evaluator => context.Server.Evaluator;

        protected FileInfo File => context.File;

        protected string Text => context.Text;

        protected TextIndex Index => context.Index;

        protected SourceLists Lists => context.Lists;

        protected Syntax Syntax => context.Syntax;

        protected Dictionary<int, SymbolResolver.Use> ByStart => context.ByStart;

        protected SymbolResolver Resolver => context.Resolver;

        protected Spans Opaque => context.Opaque;

        protected Policy Policy => context.Policy;

        // The error of what is given for a parameter or result that is declared, or null.
        protected EvalException? Unfit(string function, DeclaredParameter declared, SExprBase given, List call,
            bool converts = false) =>
            Evaluator.Unfit(function, declared, given, call, KnownAs, TypeSource.IsLanguage, context.Judgements, converts);

        protected TypeSource TypeSource => context.TypeSource;

        protected Inference Inference => context.Inference;

        protected List<Finding> Findings => context.Findings;

        protected HashSet<(TextRange, string, string)> Seen => context.Seen;

        protected HashSet<string> Reassigned => context.Reassigned;

        protected System.Collections.Generic.List<(List Form, bool HeadIsLocal, bool IsStep, TextRange Span)> Judged => context.Judged;

        protected Spans Thrown => context.Thrown;

        protected Spans Skipped => context.Skipped;

        public abstract void Run();

        protected void Report(EvalException error) => context.Report(error);

        protected void Emit(Diagnostic diagnostic, SourcePosition position, string detail, string code,
            int normal = Error) => context.Emit(diagnostic, position, detail, code, normal);

        protected DeclaredParameter? KnownAs(SExprBase given) => context.KnownAs(given);
    }
}
