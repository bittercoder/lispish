namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // One kind of thing that is wrong with the types of a file, which reports what it finds to the check.
    private abstract class CheckRule(CheckContext context)
    {
        protected CheckContext Context => context;

        // So that what is static of Evaluator can be named here, as it can in Server.
        protected Evaluator Evaluator => context.Server.Evaluator;

        protected FileInfo File => context.File;

        protected string Text => context.Text;

        protected TextIndex Index => context.Index;

        protected SourceLists Lists => context.Lists;

        protected Syntax Syntax => context.Syntax;

        protected Dictionary<int, SymbolResolver.Use> ByStart => context.ByStart;

        protected SymbolResolver Resolver => context.Resolver;

        protected Spans Opaque => context.Opaque;

        protected bool Strict => context.Strict;

        protected TypeSource TypeSource => context.Types;

        protected Inference Inference => context.Inference;

        protected List<Finding> Findings => context.Findings;

        protected HashSet<(TextRange, string, string)> Seen => context.Seen;

        protected HashSet<string> Reassigned => context.Reassigned;

        protected System.Collections.Generic.List<(List Form, bool HeadIsLocal, bool IsStep, TextRange Span)> Judged => context.Judged;

        protected Spans Thrown => context.Thrown;

        protected Spans Skipped => context.Skipped;

        public abstract void Run();

        protected void Report(EvalException error) => context.Report(error);

        protected void Emit(Diagnostic diagnostic, SourcePosition position, string detail, string code) =>
            context.Emit(diagnostic, position, detail, code);

        protected DeclaredParameter? KnownAs(SExprBase given) => context.KnownAs(given);
    }
}
