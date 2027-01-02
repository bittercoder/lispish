using System.Text.RegularExpressions;

namespace Lispish.LanguageServer;

// The types that the names of a file stand for, and what is declared or worked out of each.
internal sealed partial class Server
{
    private sealed partial class CheckContext
    {
        public int? DeclarationOf(Symbol symbol)
        {
            Need(symbol);
            if (OnlyDeclaration(symbol) is not { } declaration) return null;
            Need(declaration);
            return declaration;
        }

        // A name written at a chain's position is the one that the chain starts from.
        private Resolution? ResolutionOf(Symbol symbol)
        {
            var at = _index.Offset(symbol.Position);
            return resolver.ResolveChainRoot(at, symbol.Name) ?? resolver.Resolve(at);
        }

        // Where a name is declared, without reading anything for it; null where there is not one place that does.
        private int? OnlyDeclaration(Symbol symbol) =>
            symbol.Position.IsKnown && ResolutionOf(symbol) is { } resolution
            && resolution.Occurrences.Count(o => o.IsDeclaration) == 1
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

        // The type of a name that def gives a value in another file, or more than once in this one, where every
        // definition writes the same type: as :type, as a value written out, or as a call that says what it gives.
        private Inferred? OfDefinitions(Symbol symbol)
        {
            if (symbol.Package is not null || !symbol.Position.IsKnown || IsLocal(symbol) || IsAssigned(symbol)) return null;
            if (!_definedTypes.TryGetValue(symbol.Name, out var known))
                _definedTypes[symbol.Name] = known = DefinedType(symbol.Name);
            return known is null ? null : new(known, $"{symbol.Name} is defined as {Unify.Show(known)}");
        }

        private readonly Dictionary<string, TypeExpr?> _definedTypes = new(StringComparer.Ordinal);

        private TypeExpr? DefinedType(string written)
        {
            var origin = OriginHere(written);
            var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, written);
            if (defining.IsBuiltIn) return null;
            var definitions = defining.Named(own).Where(d => d.SymbolKind != 6).ToList();
            // The one definition of this file is followed from where the name is bound.
            if (definitions.Count == 0 || definitions.Count == 1 && defining.Uri == file.Uri
                // Any file may share the name, so a set! of it anywhere means its type is not told.
                || server._workspace.Files.Any(f => Sets(f.Text, own)))
                return null;
            var source = defining.Uri == file.Uri ? lists : server.Parsed(defining);
            var types = definitions
                .Select(d => FormAt(source, d.Start) is { } form ? WrittenType(defining, source, form) : null)
                .Distinct().Take(2).ToList();
            return types is [var type] ? type : null;
        }

        private static bool Sets(string text, string name) => text.Contains("set!", StringComparison.Ordinal)
            && Regex.IsMatch(text, $@"\(set!\s+(?:[^\s()/]+/)?{Regex.Escape(name)}(?![^\s()\[\]{{}}])");

        private TypeExpr? WrittenType(FileInfo defining, SourceLists source, List form)
        {
            if (MetaClause.TakeDef(form).Left is not { Count: 3, First: Symbol { Name: "def" } } definition) return null;
            if (definition[1] is List annotated && TypeSyntax.IsAnnotated(annotated)
                && annotated[annotated.Count - 2] is KeywordValue && TypeSyntax.Split(annotated) is (_, var written))
                return ReadWritten(defining, source, written);

            if (Inference.LiteralName(definition[2]) is { } name) return new NamedType(name);
            return definition[2] is List { First: Symbol head } call
                && MadeBy(defining, source, head, call) is { } made
                ? ReadWritten(defining, source, made)
                : null;
        }

        // The type that a call says it gives: the class of new, a record of the defining file, or what one of its
        // functions declares that it returns.
        private SExprBase? MadeBy(FileInfo defining, SourceLists source, Symbol head, List call)
        {
            if (head.Name == "new") return call.Count > 1 && call[1] is Symbol made && !made.Name.Contains('<') ? made : null;
            if (server._workspace.Files.Any(f => Sets(f.Text, head.Name))
                || defining.Named(head.Name).Where(d => d.SymbolKind != 6).Take(2).ToList() is not [var definition]
                || FormAt(source, definition.Start) is not { } form
                || MetaClause.TakeDef(form).Left is not { First: Symbol defines } left)
                return null;
            var word = Evaluator.Unprefixed(defines.Name);
            if (word == "defrecord") return left[1] is Symbol record && record.Name == head.Name ? head : null;
            // A generic function's result depends on its arguments, and a defn-async gives a task.
            if (word != "defn" || left.Count <= DefnLayout.ParametersAt(left) || left[1] is not Symbol plain
                || plain.Name.Contains('<'))
                return null;
            var header = left.Take(DefnLayout.BodyAt(left)).ToList();
            var returns = header.FindIndex(part => part is KeywordValue { Name: "returns" });
            return returns >= 0 && returns + 1 < header.Count ? header[returns + 1] : null;
        }

        private TypeExpr? ReadWritten(FileInfo defining, SourceLists source, SExprBase written)
        {
            try
            {
                var read = TypeSyntax.Read(written, Named(defining, source, quiet: true));
                return read.Equals(TypeExpr.Any) ? null : read;
            }
            catch (EvalException)
            {
                // Said when the defining file is checked.
                return null;
            }
        }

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
                    || use.IsLocal || IsAssigned(head))
                    return null;
                var found = CalleeOnce(use.Name);
                // An async function gives a task, not what it declares.
                return found is var (function, _) && !function.IsAsync && function.TypeVariables.Count == 0
                    ? ResultOf(function, made)
                    : null;
            }

            if (given is not Symbol symbol) return null;
            Need(symbol);
            if (!symbol.Position.IsKnown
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
