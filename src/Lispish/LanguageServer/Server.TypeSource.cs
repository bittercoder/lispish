namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // What inference is told by the check that asks it, which is set up once the file has been read.
    private sealed class TypeSource : ITypeSource
    {
        public Func<Symbol, Inferred?> Declared { get; set; } = static _ => null;

        public Func<Symbol, DeclaredParameter?> DeclaredAs { get; set; } = static _ => null;

        public Func<Symbol, int?> BindingOf { get; set; } = static _ => null;

        public Func<Symbol, bool> IsMacro { get; set; } = static _ => false;

        public Func<List, Inferred?> StaticResult { get; set; } = static _ => null;

        public Func<Symbol, Inferred?> Constructed { get; set; } = static _ => null;

        public Func<List, Inferred?> MemberResult { get; set; } = static _ => null;

        public Func<Symbol, Callable?> CalleeOf { get; set; } = static _ => null;
        public Func<List, (CallSignature, List)?> DotNetCall { get; set; } = static _ => null;

        public Func<List, IReadOnlyList<DelegateArgument>> Delegates { get; set; } = static _ => [];

        public Func<Symbol, bool> IsLanguage { get; set; } = static _ => false;

        public Func<Symbol, Inferred?> ResultOf { get; set; } = static _ => null;

        public Func<Symbol, string, Inferred?> Property { get; set; } = static (_, _) => null;

        public Func<SExprBase, IReadOnlyList<string>, TypeExpr?> ReadType { get; set; } = static (_, _) => null;

        public Func<Symbol, string?> DotNetTypeName { get; set; } = static _ => null;

        public Func<Symbol, Evaluator.SpecialForm?> ShapeOf { get; set; } = static _ => null;

        public Func<Symbol, string?> FrameVerb { get; set; } = static _ => null;

        public Func<List, TypeExpr?> QueueOf { get; set; } = static _ => null;

        public Action<string, SourcePosition, string, string, string, IReadOnlyList<string>, Inferred> UnknownColumn
        {
            get;
            set;
        } = static (_, _, _, _, _, _, _) => { };

        public Action<string, SourcePosition, string, Inferred, string, Question, string?> Report { get; set; } =
            static (_, _, _, _, _, _, _) => { };

        public Action<string, SourcePosition, string, Inferred, string> MayLackKey { get; set; } = static (_, _, _, _, _) => { };

        Inferred? ITypeSource.Declared(Symbol name) => Declared(name);

        DeclaredParameter? ITypeSource.DeclaredAs(Symbol name) => DeclaredAs(name);

        int? ITypeSource.BindingOf(Symbol name) => BindingOf(name);

        bool ITypeSource.IsMacro(Symbol head) => IsMacro(head);

        public Func<Symbol, ServerDefinition?> ServerOf { get; set; } = static _ => null;

        ServerDefinition? ITypeSource.ServerOf(Symbol name) => ServerOf(name);

        Inferred? ITypeSource.StaticResult(List call) => StaticResult(call);

        Inferred? ITypeSource.Constructed(Symbol written) => Constructed(written);

        Inferred? ITypeSource.MemberResult(List call) => MemberResult(call);

        public Func<Symbol, (string, List)?> TestOf { get; set; } = static _ => null;

        Callable? ITypeSource.CalleeOf(Symbol head) => CalleeOf(head);
        (string, List)? ITypeSource.TestOf(Symbol head) => TestOf(head);
        public TypeExpr? GraphType { get; set; }

        public Func<Symbol, bool> IsRedefined { get; set; } = static _ => false;
        bool ITypeSource.IsRedefined(Symbol head) => IsRedefined(head);

        public Func<Symbol, List?> DefinitionOf { get; set; } = static _ => null;
        List? ITypeSource.DefinitionOf(Symbol name) => DefinitionOf(name);
        (CallSignature, List)? ITypeSource.DotNetCall(List call) => DotNetCall(call);

        IReadOnlyList<DelegateArgument> ITypeSource.Delegates(List call) => Delegates(call);

        bool ITypeSource.IsLanguage(Symbol head) => IsLanguage(head);

        Inferred? ITypeSource.ResultOf(Symbol head) => ResultOf(head);

        public Func<Symbol, Inferred?> AwaitedOf { get; set; } = static _ => null;

        Inferred? ITypeSource.AwaitedOf(Symbol head) => AwaitedOf(head);

        Inferred? ITypeSource.Property(Symbol target, string name) => Property(target, name);

        TypeExpr? ITypeSource.ReadType(SExprBase type, IReadOnlyList<string> variables) => ReadType(type, variables);

        string? ITypeSource.DotNetTypeName(Symbol written) => DotNetTypeName(written);

        Evaluator.SpecialForm? ITypeSource.ShapeOf(Symbol head) => ShapeOf(head);

        string? ITypeSource.FrameVerb(Symbol head) => FrameVerb(head);

        TypeExpr? ITypeSource.QueueOf(List call) => QueueOf(call);

        void ITypeSource.UnknownColumn(string message, SourcePosition at, string label, string hint, string name,
            IReadOnlyList<string> near, Inferred origin) => UnknownColumn(message, at, label, hint, name, near, origin);

        void ITypeSource.Report(string message, SourcePosition at, string label, Inferred origin, string hint,
            Question raised, string? headline) => Report(message, at, label, origin, hint, raised, headline);

        void ITypeSource.MayLackKey(string message, SourcePosition at, string label, Inferred origin, string hint) =>
            MayLackKey(message, at, label, origin, hint);

        public Func<SExprBase, TypeExpr, TypeExpr, bool, bool, Question?> Raises { get; set; } =
            static (_, given, wanted, _, _) => Relations.Refuses(given, wanted) ? Question.NeverFits : null;

        Question? ITypeSource.Raises(SExprBase site, TypeExpr given, TypeExpr wanted, bool fromLookup, bool declared) =>
            Raises(site, given, wanted, fromLookup, declared);
    }
}
