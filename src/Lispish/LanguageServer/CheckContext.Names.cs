namespace Lispish.LanguageServer;

// The types that the names of a file stand for, and what is declared or worked out of each.
internal sealed partial class Server
{
    private sealed partial class CheckContext
    {
        public int? DeclarationOf(Symbol symbol)
        {
            Need(symbol);
            if (Resolved(symbol) is not { } declaration) return null;
            Need(declaration);
            return declaration;
        }

        // A name written at a chain's position is the one that the chain starts from.
        private Resolution? ResolutionOf(Symbol symbol)
        {
            var at = _index.Offset(symbol.Position);
            return resolver.ResolveChainRoot(at, symbol.Name) ?? resolver.Resolve(at);
        }

        // Where a name is declared, without reading anything for it.
        private int? Resolved(Symbol symbol) =>
            symbol.Position.IsKnown
            && ResolutionOf(symbol) is { } resolution
            && resolution.Occurrences.Count(o => o.IsDeclaration) == 1
            && (!_reassigned.Contains(symbol.Name) || _setLocals.ContainsKey(resolution.Declaration!.Range.Start))
                ? resolution.Declaration!.Range.Start
                : null;

        public Dictionary<string, TypeExpr> Records() => TypesIn(file, lists);

        private Dictionary<string, TypeExpr> TypesIn(FileInfo from, SourceLists source)
        {
            if (!_programs.TryGetValue(from.Uri, out var types))
                _programs[from.Uri] = types = server.TypesOf(from, source, constraints: _constraints);
            return types;
        }

        // What a name of the session holds, where the text binds nothing by it.
        private Inferred? OfSession(Symbol symbol) =>
            server.Session is not null && DeclarationOf(symbol) is null && !_reassigned.Contains(symbol.Name)
            && !file.Named(symbol.Name).Any() && Evaluator.TypeOfName(symbol.Name, server.Session) is { } type
                ? new(type)
                : null;

        // Whether the test of a case is in scope wherever its constructor is. Without it a pattern of the case is a type's.
        public bool SeesTest(string name) =>
            file.Named(name).Any()
            || server._crossFile.OriginOf(file, name) is not { File.ModuleName: not null } origin || origin.File == file
            || server._crossFile.OriginOf(file, name + "?") is not null
            || server.Session?.TryLookup(name + "?", out _) == true;

        // What a global of the language holds, where the file and what it requires have nothing of the name.
        private Inferred? OfLanguage(Symbol symbol)
        {
            // A name that something in the text binds or assigns is not the language's.
            if (symbol.Package is not null || !symbol.Position.IsKnown || _reassigned.Contains(symbol.Name)
                || resolver.Resolve(_index.Offset(symbol.Position)) is { } bound && bound.Occurrences.Any(o => o.IsDeclaration)
                || file.Named(symbol.Name).Any()
                || server._crossFile.OriginOf(file, symbol.Name) is not null)
                return null;
            if (symbol.Name == "*args*") return new(new NamedType("List", new NamedType("String")));
            return Evaluator.ValueWithoutRunning(symbol.Name) is BuiltinFunction or ClosureValue or GenericFunction
                ? new(new NamedType("Function"))
                : null;
        }

        // What names mean as types in a file. Those of no type are reported where asked, if every name can be told.
        public Func<Symbol, TypeExpr> Named(FileInfo from, SourceLists source, bool unknown = false, bool quiet = false)
        {
            return written =>
            {
                if (!quiet && from.Uri == file.Uri && written.Position.IsKnown
                    && TypeSyntax.Canonical(written.Name) is var spelled && spelled != written.Name)
                    Spelled(written, spelled);
                var types = TypesIn(from, source);
                if (types.GetValueOrDefault(written.Name) is { } own) return own;
                if (Evaluator.TypeWithoutRunning(written, server.Session) is { } known) return known;
                // A file of the language's own, which says what others of them it needs, sees their private types.
                if ((source.Needs || from.ModuleName is { } module && Libraries.IsReserved(module))
                    && Evaluator.SharedShape(written.Name) is { } shared)
                    return shared;
                var name = written.Name;
                if (unknown && written.Position.IsKnown && server.HowToName(from, name) is { } how)
                    Emit(Evaluator.UnknownTypeDiagnostic(written) with { Hint = how, Fixes = [] }, written.Position,
                        $"unknown type {name}", "unknown-type");
                // A full name may be of an assembly that is not loaded here.
                else if (unknown && written.Position.IsKnown
                    && (name.StartsWith("lispish/", StringComparison.Ordinal)
                        || name.IndexOfAny(['.', '/']) < 0 && names.Complete && !names.Known.Contains(name)
                        && !server._workspace.Files.Any(f => f.Named(name).Any())))
                    Emit(Evaluator.UnknownTypeDiagnostic(written), written.Position, $"unknown type {name}", "unknown-type");

                return TypeExpr.Any;
            };
        }

        // What is declared of a name, or of what a call gives.
        public DeclaredParameter? DeclaredAs(SExprBase given)
        {
            if (given is List { IsEmpty: false, First: Symbol head } made)
            {
                if (!made.Position.IsKnown || !byStart.TryGetValue(_index.Offset(head.Position), out var use)
                    || use.IsLocal || _reassigned.Contains(use.Name))
                    return null;
                var found = CalleeOnce(use.Name);
                // An async function gives a task, not what it declares.
                return found is var (function, _) && !function.IsAsync && function.TypeVariables.Count == 0
                    ? ResultOf(function, made)
                    : null;
            }

            if (given is not Symbol symbol) return null;
            Need(symbol);
            if (!symbol.Position.IsKnown || _reassigned.Contains(symbol.Name)
                || ResolutionOf(symbol) is not { } resolution
                || resolution.Occurrences.Count(o => o.IsDeclaration) != 1)
                return null;
            Need(resolution.Declaration!.Range.Start);
            return _declaredAt.GetValueOrDefault(resolution.Declaration!.Range.Start);
        }

        // What match is told when it runs, which assigning the parameter does not change.
        public TypeExpr? ParameterDeclared(SExprBase given) =>
            given is Symbol { Position.IsKnown: true } symbol
            && resolver.Resolve(_index.Offset(symbol.Position)) is { Declaration: { } declaration }
                ? _parametersAt.GetValueOrDefault(declaration.Range.Start)
                : null;

        // What is declared, or else what can be worked out. Where a test narrows a name, what is worked out says more.
        public DeclaredParameter? KnownAs(SExprBase given) => (Inference.Narrows(given) ? null : DeclaredAs(given))
            ?? (Inference.TypeOf(given) is not { } found ? null
                : found.Matched ? new DeclaredParameter("it", found.Type, found.Type.ToString(), default)
                    { Matched = true, OwnChoices = found.OwnChoices }
                : new DeclaredParameter("it", found.Type, Unify.Show(found.Type), found.At)
                {
                    Why = found.Why ?? "it is this", Lookup = found.Lookup, CopyOf = found.StillDeclared,
                    OwnChoices = found.OwnChoices
                });

        // What a call gives, as far as its arguments pick it.
        private static DeclaredParameter? ResultOf(ClosureValue function, List call) =>
            function.Returns is { Type.Spelling.Match: { } match } all && match.ResultOf(function, all.Type, call) is { } chosen
                ? all with { Type = chosen }
                : function.Returns;
    }
}
