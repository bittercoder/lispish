namespace Lispish.LanguageServer;

// What a call of a file calls, and the signature that it declares.
internal sealed partial class Server
{
    private sealed partial class CheckContext
    {
        // Null too where the name is defined more than once.
        public DeclaredType? RecordCalled(string name)
        {
            if (_called.TryGetValue(name, out var known)) return known;
            var origin = server._crossFile.OriginOf(file, name);
            var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, name);
            var once = !defining.IsBuiltIn
                && defining.Definitions.Where(d => d.Name == own && d.SymbolKind != 6).Take(2).ToList()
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
            : file.Definitions.All(d => d.Name != name)
              && (server.Session is null || Evaluator.ValueWithoutRunning(name, server.Session) == Evaluator.ValueWithoutRunning(name))
              && Evaluator.LibrarySignature(name) is { } signature && !Members().Contains(name)
                ? signature
                : null;

        // The same of a function of a module that ships with Lispish, such as f/column.
        private CallSignature? Shipped(Origin origin, string name)
        {
            if (!origin.File.IsBuiltIn) return null;
            var definition = origin.File.Definitions.FirstOrDefault(d => d.Name == origin.Name && d.SymbolKind == Definitions.Function);
            if (definition is null || SignatureOfDefinition(origin.File.Text, definition) is not { } written) return null;
            var typed = RequiredLibraries.Typed(origin.File.ModuleName!, definition, written) with { Name = name };
            return typed.Parameters.Any(p => p.Type is not null) || typed.Result is not null ? typed : null;
        }

        // The signature of the function that a macro makes by a name, where its shape says what that is.
        public CallSignature? Made(string name)
        {
            if (_made.TryGetValue(name, out var known)) return known;
            _made[name] = null;
            var definitions = file.Definitions.Where(d => d.Name == name && d.SymbolKind != 6).Take(2).ToList();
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
            var origin = server._crossFile.OriginOf(file, name);
            // What ships with Lispish has its types in the tables, which its source only adds to for options.
            if (origin?.File.IsBuiltIn == true) return null;
            var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, name);
            var definitions = defining.Definitions.Where(d => d.Name == own && d.SymbolKind != 6).Take(2).ToList();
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
