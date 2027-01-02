namespace Lispish.LanguageServer;

// What a call of a file calls, and the signature that it declares.
internal sealed partial class Server
{
    private readonly Dictionary<string, SourceLists> _shippedLists = [];

    private sealed partial class CheckContext
    {
        // Found once, as it takes a look at every file of the workspace.
        private System.Collections.Generic.List<FileInfo>? _loaders;

        // Where a name that the file writes is from, which may be a file that loads it.
        private Origin? OriginHere(string name) =>
            server._crossFile.OriginOf(file, name)
            ?? server.OriginInLoader(file, _loaders ??= [.. server.SharingLoaders(file)], name);

        // Null too where the name is defined more than once.
        public DeclaredType? RecordCalled(string name)
        {
            if (_called.TryGetValue(name, out var known)) return known;
            var origin = OriginHere(name);
            var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, name);
            var once = !defining.IsBuiltIn
                && defining.Named(own).Where(d => d.SymbolKind != 6).Take(2).ToList()
                    is [{ Form: "defrecord" or "defunion" }];
            var types = !once ? null
                : defining.Uri == file.Uri ? Records()
                : TypesIn(defining, new SourceLists(defining.Text));
            return _called[name] = types?.GetValueOrDefault(own) is DeclaredType { IsRecord: true } record ? record : null;
        }

        public (ClosureValue Closure, bool Macro)? CalleeOnce(string name) =>
            _callees.TryGetValue(name, out var known) ? known : _callees[name] = Callee(name);

        public CallSignature? LibraryOnce(string name) =>
            _libraries.TryGetValue(name, out var known) ? known : _libraries[name] = Library(name);

        // The signature of the library's function that a name calls, where the file has no other by it.
        private CallSignature? Library(string name) =>
            server._crossFile.OriginOf(file, name) is { } origin ? Shipped(origin, name)
            : !file.Named(name).Any()
              && (server.Session is null || Evaluator.ValueWithoutRunning(name, server.Session) == Evaluator.ValueWithoutRunning(name))
              && Evaluator.LibrarySignature(name) is { } signature && !Members().Contains(name)
                ? signature
                : null;

        // The same of a function of a module that ships with Lispish, such as f/column.
        private CallSignature? Shipped(Origin origin, string name)
        {
            if (!origin.File.IsBuiltIn) return null;
            var definition = origin.File.Named(origin.Name).FirstOrDefault(d => d.SymbolKind == Definitions.Function);
            if (definition is null || SignatureOfDefinition(origin.File.Text, definition) is not { } written) return null;
            var typed = RequiredLibraries.Typed(origin.File.ModuleName!, definition, written) with { Name = name };
            if (written.Result is not null && ResultOfModule(origin.File, definition) is { } result)
                typed = typed.Returning(result);
            return typed.Parameters.Any(p => p.Type is not null) || typed.Result is not null ? typed : null;
        }

        // A record or an alias that the module declares has to be read with the module's types, as another file's have
        // nothing by its bare name.
        private TypeExpr? ResultOfModule(FileInfo module, Definition definition)
        {
            // A shipped module's text never changes, so it is parsed once.
            if (!server._shippedLists.TryGetValue(module.Uri, out var source))
                server._shippedLists[module.Uri] = source = new SourceLists(module.Text);
            if (source.At(definition.Start) is not { } form
                || form.SkipWhile(part => part is not KeywordValue { Name: "returns" }).Skip(1).FirstOrDefault()
                    is not { } returns)
                return null;
            var types = TypesIn(module, source);
            var own = false;
            var named = Named(module, source, quiet: true);
            var read = TypeSyntax.Read(TypeSyntax.Undescribed(returns), symbol =>
            {
                own |= types.ContainsKey(symbol.Name)
                       || module.Named(symbol.Name).Any(d => d.Aliased is not null);
                return named(symbol);
            });
            return own && !read.Equals(TypeExpr.Any) ? read : null;
        }

        // The signature of the function that a macro makes by a name, where its shape says what that is.
        public CallSignature? Made(string name)
        {
            if (_made.TryGetValue(name, out var known)) return known;
            _made[name] = null;
            var definitions = file.Named(name).Where(d => d.SymbolKind != 6).Take(2).ToList();
            return _made[name] = definitions is [{ Broken: false } definition] && lists.At(definition.Start) is { } form
                ? Inference.DefinedBy(form, name)
                : null;
        }

        // What a protocol or an interface names its functions is in no list of definitions.
        private HashSet<string> Members()
        {
            if (_members is not null) return _members;
            _members = new HashSet<string>(StringComparer.Ordinal);
            server.TypesOf(file, lists, _members, _constraints);
            return _members;
        }

        // What a name calls, where there is one thing that it can be.
        private (ClosureValue Closure, bool Macro)? Callee(string name)
        {
            var (origin, defining, definitions) = DefinitionsOf(name);
            // What ships with Lispish has its types in the tables, which its source only adds to for options.
            if (origin?.File.IsBuiltIn == true) return null;
            if (definitions.Count > 1)
                definitions = AsOne(defining.Uri == file.Uri ? lists : server.Parsed(defining), definitions);
            if (definitions is [var definition])
            {
                if (definition.Broken) return null;
                var here = defining.Uri == file.Uri;
                var source = here ? lists : new SourceLists(defining.Text);
                var at = here ? _index : new TextIndex(defining.Text);
                if (FormAt(source, definition.Start) is not { } form
                    || Function(defining, source, form, unknown: false) is not var (closure, _))
                    return null;
                return (here ? closure : Elsewhere(closure), definition.Form == "defmacro");
            }

            if (definitions.Count > 0 || !names.Complete && server.Session is null) return null;
            return Evaluator.ValueWithoutRunning(name, server.Session) switch
            {
                // What the language's own declares of itself is for running and strict mode: a call is judged by LibraryTypes.
                ClosureValue closure when Evaluator.LibraryNameOf(name, closure) is null
                    && (closure.Types is not null || closure.Returns is not null || closure.Rules is not null)
                    => (Elsewhere(closure), false),
                _ => null
            };
        }

        private (string, List)? TestOnce(string name) =>
            _tests.TryGetValue(name, out var known) ? known : _tests[name] = Test(name);

        private (string, List)? Test(string name)
        {
            var (origin, defining, definitions) = DefinitionsOf(name);
            // What ships with Lispish, and what only the session has, is read from its value.
            if (origin?.File.IsBuiltIn == true || definitions.Count == 0)
                return Evaluator.ValueWithoutRunning(name, server.Session) is ClosureValue
                    {
                        Parameters: [var taken], Body: [List body], IsAsync: false, IsVariadic: false,
                        OptionalCount: 0, KeyCount: 0
                    }
                    ? (taken.TrimEnd(), Unplaced(body))
                    : null;

            if (definitions is not [{ Broken: false } definition]) return null;
            var source = defining.Uri == file.Uri ? lists : new SourceLists(defining.Text);
            if (FormAt(source, definition.Start) is not { Count: > 3, First: Symbol head } form
                || Evaluator.Unprefixed(head.Name) is var word && (!DefinitionHeads.IsDefn(word) || DefinitionHeads.IsAsync(word)))
                return null;
            var start = DefnLayout.BodyAt(form);
            return form.Count == start + 1 && form[start] is List test
                && Evaluator.SplitTypes(BindingList.Build([.. TextDefinition.Parameters(form, word)], default)).Parameters
                    is [Symbol parameter]
                // A name that the defining file gives another meaning would be read here as the language's own.
                && (defining.Uri == file.Uri || !Heads(test).Any(h => defining.Named(h).Any()
                    || server._crossFile.OriginOf(defining, h) is not null))
                ? (parameter.Name, Unplaced(test))
                : null;
        }

        private static IEnumerable<string> Heads(List code) =>
            code.OfType<List>().SelectMany(Heads).Concat(code is { IsEmpty: false, First: Symbol head } ? [head.Name] : []);

        // A body may be of another file, whose positions say nothing of what is looked up in this one. Without one, a
        // function of the program that the body calls is not followed, so a predicate that calls itself ends.
        private static List Unplaced(List test) => (List)test.MapPositions(_ => default);

        // Where a name is defined, and what defines it there; a second definition is enough to tell that there is not one.
        private (Origin? Origin, FileInfo File, System.Collections.Generic.List<Definition> Definitions) DefinitionsOf(
            string name)
        {
            var origin = OriginHere(name);
            var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, name);
            var definitions = defining.Named(own).Where(d => d.SymbolKind != 6).ToList();
            return (origin, defining, definitions);
        }

        // Functions of one name that declare the same parameters and result are one function to a caller, so the last
        // stands for them all.
        private static System.Collections.Generic.List<Definition> AsOne(
            SourceLists source, System.Collections.Generic.List<Definition> definitions)
        {
            if (definitions.Count < 2) return definitions;
            var headers = definitions.Select(d => FormAt(source, d.Start) is { } form ? Header(form) : null)
                .Distinct().Take(2).ToList();
            return headers is [not null] ? [definitions[^1]] : definitions;
        }

        // Null where the form does not say what it returns.
        private static string? Header(List form)
        {
            form = MetaClause.TakeDef(form).Left;
            if (form.First is not Symbol head || !DefinitionHeads.IsDefn(Evaluator.Unprefixed(head.Name))
                || form.Count <= DefnLayout.ParametersAt(form))
                return null;
            var header = form.Take(DefnLayout.BodyAt(form)).ToList();
            return header.Any(part => part is KeywordValue { Name: "returns" })
                ? string.Join(' ', header.Select(part => part.ToSyntax()))
                : null;
        }

        private static List? FormAt(SourceLists source, int offset)
        {
            try
            {
                return source.At(offset);
            }
            catch (ParseException)
            {
                return null;
            }
        }

        // Where a type was declared in another text cannot be shown beside this one.
        private static ClosureValue Elsewhere(ClosureValue closure) => closure with
        {
            Types = closure.Types is not { } types
                ? null
                : types with { Each = [.. types.Each.Select(d => d is null ? null : d with { At = default })] },
            Rules = closure.Rules is not { } rules ? null : [.. rules.Select(r => r with { At = default })],
            Returns = closure.Returns is { } returns ? returns with { At = default } : null
        };

        // The function that a form makes, where it declares types, with its parameters as written.
        private (ClosureValue Closure, List Parameters)? Function(FileInfo from, SourceLists source, List form, bool unknown)
        {
            if (form is not { Count: >= 2, First: Symbol head }) return null;
            var word = Evaluator.Unprefixed(head.Name);
            if (word is "def") form = MetaClause.TakeDef(form).Left;
            if (word is "defmacro") form = MetaClause.Take(form, 2).Left;
            // A conversion declares what a fn of the same parameter, result and body does.
            if (word == "defconversion")
            {
                var at = form[1] is KeywordValue ? 2 : 1;
                if (form.Count <= at) return null;
                form = BindingList.Build([new Symbol("fn") { Position = head.Position }, .. form.Skip(at)], form.Position);
                word = "fn";
            }
            var (name, parameters) = word switch
            {
                _ when DefinitionHeads.IsDefn(word) && form.Count > DefnLayout.ParametersAt(form) =>
                    ((form[1] as Symbol)?.Name, TextDefinition.Parameters(form, word)),
                "defmacro" when form.Count > 2 => ((form[1] as Symbol)?.Name, TextDefinition.Parameters(form, word)),
                _ when DefinitionHeads.IsLambda(word) => (null, BindingList.Items(form[1])),
                _ when DefinitionHeads.IsDefine(word) && form[1] is List { IsEmpty: false } signature =>
                    ((signature.First as Symbol)?.Name, TextDefinition.Parameters(form, word)),
                // (def name (fn [a] a)) names what it defines.
                _ when DefinitionHeads.IsDefine(word) && form.Count == 3 && form[2] is List { Count: >= 2, First: Symbol lambda } made
                    && DefinitionHeads.IsLambda(Evaluator.Unprefixed(lambda.Name)) =>
                    ((form[1] as Symbol)?.Name, BindingList.Items(made[1])),
                _ => (null, null)
            };
            if (parameters is null) return null;
            var (bare, typeVariables) = name is null ? (name, []) : GenericName.Split(name);
            var list = parameters as List ?? BindingList.Build([.. parameters], form.Position);
            // (def name (fn ...)) declares its rules inside the fn.
            var function = DefinitionHeads.IsDefine(word) && form is { Count: 3 } && form[2] is List lambdaForm ? lambdaForm : form;
            return Evaluator.ReadWithoutRunning(bare ?? "the function", list, Named(from, source, unknown),
                    function.FirstOrDefault(DeclaredRules.IsDeclaration), ResultIn(word, form), typeVariables, ConstraintNamed) is { } read
                    && (read.Types is not null || read.Rules is not null || read.Returns is not null || typeVariables.Count > 0)
                ? (read with
                {
                    IsAsync = DefinitionHeads.IsAsync(word)
                        || function.First is Symbol lambdaHead && DefinitionHeads.IsAsync(Evaluator.Unprefixed(lambdaHead.Name))
                }, list)
                : null;
        }
    }
}
