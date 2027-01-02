namespace Lispish.LanguageServer;

// The answers that inference gets about the file.
internal sealed partial class Server
{
    private sealed partial class CheckContext
    {
        public Inferred? TypeOf(SExprBase code)
        {
            Need(code);
            return Inference.TypeOf(code);
        }

        private void SetUpTypeSource()
        {
            SetUpNames();
            SetUpCalls();
            SetUpMembers();
            SetUpReports();
        }

        private void SetUpNames()
        {
            _typeSource.Declared = symbol => DeclaredAs(symbol) is { } declared
                ? new Inferred(declared.Type, $"{symbol.Name} is declared {declared.Written}", declared.At)
                    { Declaration = declared }
                : symbol.Name.Split('.') is [var owner, var property]
                    && Property(new Symbol(owner) { Position = symbol.Position }, property) is { } held
                    ? held
                    : WalkChain(symbol, 0) is { } read
                    ? new(read, $"{symbol.Name} gives {Unify.Show(read)}")
                    : OfSession(symbol) ?? OfLanguage(symbol);
            _typeSource.Property = Property;
            _typeSource.IsMacro = head =>
                head.Position.IsKnown && byStart.TryGetValue(_index.Offset(head.Position), out var use) && !use.IsLocal
                && CalleeOnce(use.Name) is { Macro: true };
            _typeSource.BindingOf = DeclarationOf;
            // Asked of every call, so remembered by name.
            var languages = Remembered(name => !file.Named(name).Any() && server._crossFile.OriginOf(file, name) is null);
            _typeSource.IsLanguage = head =>
                !(head.Position.IsKnown && byStart.TryGetValue(_index.Offset(head.Position), out var use) && use.IsLocal)
                && languages(head.Name);
            var results = new Dictionary<string, Inferred?>(StringComparer.Ordinal);
            var byName = file.Definitions.Where(d => d.SymbolKind != 6).ToLookup(d => d.Name, StringComparer.Ordinal);
            _typeSource.ResultOf = head =>
            {
                if (!head.Position.IsKnown || !byStart.TryGetValue(_index.Offset(head.Position), out var use)
                    || use.IsLocal || _reassigned.Contains(use.Name))
                    return null;
                if (results.TryGetValue(use.Name, out var known)) return known;
                // A function in terms of itself gives nothing that is known from that call.
                results[use.Name] = null;
                var origin = server._crossFile.OriginOf(file, use.Name);
                var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, use.Name);
                // What a module that ships with Lispish gives is in its types, not in how it is written.
                if (origin?.File.IsBuiltIn == true) return null;
                var gives = origin is null && !byName[own].Any() ? server.ResultInSession(own)
                    : defining.Uri != file.Uri ? server.ResultElsewhere(defining, own)
                    : Body(byName[own], lists) is { } body ? TypeOf(body)
                    : null;
                return results[use.Name] = gives is null || gives.Type.Equals(TypeExpr.Any) || gives.Type is NamedType { Name: "Nothing" }
                    ? null
                    : new(SumTypes.Widened(gives.Type), $"{use.Name} gives {Unify.Show(SumTypes.Widened(gives.Type))}");
            };
            _typeSource.FrameVerb = head =>
                head.Position.IsKnown && byStart.TryGetValue(_index.Offset(head.Position), out var use) && use.IsLocal
                || file.Named(head.Name).Any()
                    ? null
                    // What a session has required, the text of a line need not.
                    : FrameVerbNames.Named(head.Name, file.Requires,
                        name => server.Session is null ? null : Evaluator.LibraryNameIn(server.Session, name));
            _typeSource.QueueOf = call =>
            {
                if (call is not { Count: 2 or 3, First: Symbol head } || !head.Name.EndsWith("queue-of", StringComparison.Ordinal)
                    || GlobalName(head) is not { } name
                    || server._crossFile.OriginOf(file, name) is not
                        { Name: "queue-of", File: { IsBuiltIn: true, ModuleName: "lispish.stm" } })
                    return null;
                try
                {
                    return new NamedType(QueueValue.TypeName,
                        TypeSyntax.Read(call[1], Named(file, lists, unknown: true), ConstraintNamed));
                }
                catch (EvalException)
                {
                    // Said when the queue is made.
                    return null;
                }
            };
            _typeSource.UnknownColumn = (message, at, label, hint, name, near, origin) => Emit(new Diagnostic("Unknown column")
            {
                Primary = new Label(at, label),
                Text = message,
                Hint = hint,
                Fixes = FixEdits.Renames(at, name, near)
            }, at, message, "unknown-column");
        }

        private void SetUpCalls()
        {
            var shapes = FormsInText.Of(text, server.FormsFor(file), syntax);
            _typeSource.ShapeOf = head =>
                head.Position.IsKnown && byStart.TryGetValue(_index.Offset(head.Position), out var use) && !use.IsLocal
                    ? shapes.Find(use.Name)
                    : null;
            _typeSource.ReadType = (written, variables) =>
            {
                try
                {
                    var named = Named(file, lists);
                    return TypeSyntax.Read(written, symbol => variables.Contains(symbol.Name) ? new TypeVariable(symbol.Name) : named(symbol));
                }
                catch (EvalException)
                {
                    return null;
                }
            };
            _typeSource.DotNetTypeName = written =>
                Named(file, lists, quiet: true)(written) is NamedType { Name: var name } && DotNet.TryFindType(name, out _)
                    ? name
                    : null;
            _typeSource.CalleeOf = head =>
            {
                if (GlobalName(head) is not { } name) return null;
                if (Records().GetValueOrDefault(name) is DeclaredType { IsRecord: true } record)
                    return new Callable.Constructor(record);
                var found = CalleeOnce(name);
                if (found is var (closure, macro)) return macro ? null : new Callable.Program(closure);
                if (Made(name) is { } made) return new Callable.Library(made);
                var library = LibraryOnce(name);
                return library is null || !server.LibraryClaims ? null : new Callable.Library(library);
            };
            _typeSource.GraphType = (Evaluator.ValueWithoutRunning("Flow") as TypeAliasValue)?.Type;
            _typeSource.ServerOf = head =>
                GlobalName(head) is not { } name ? null
                : Records().GetValueOrDefault(name) is ServerType read ? read.Definition
                // One that an earlier input of the session defined.
                : server.Session is { } session && !file.Named(name).Any()
                  && Evaluator.TypeWithoutRunning(head, session) is ServerType ran ? ran.Definition
                : null;
            _typeSource.TestOf = head => GlobalName(head) is { } name ? TestOnce(name) : null;
            _typeSource.DotNetCall = call =>
            {
                if (call.First is not Symbol head || _reassigned.Contains(head.Name)) return null;
                var instance = head.Package is null && DotNet.IsMemberName(head.Name);
                var made = head is { Package: null, Name: "new" } && _typeSource.IsLanguage(head);
                if (head.Package is null && !instance && !made) return null;
                var taken = made || instance ? 1 : 0;
                if (call.Count <= taken) return null;
                var written = head.Package is { } package ? new Symbol(package) { Position = head.Position }
                    : made ? call[1] as Symbol
                    // The receiver's type is what is declared of it, or the class that it is made of on the spot.
                    : call[1] is List { Count: > 1, First: Symbol { Name: "new" } } constructed ? constructed[1] as Symbol
                    : Inference.TypeOf(call[1])?.Type is NamedType { Arguments.Count: 0 } of ? new Symbol(of.Name)
                    : null;
                if (written is null || Named(file, lists, quiet: true)(written) is not NamedType { Name: var typeName })
                    return null;
                if ((made ? MadeBy(typeName) : OfDotNet(typeName)) is not { } type) return null;
                var name = made ? $"new {DotNet.NameOf(type)}" : head.ToSyntax();
                var member = made ? "new" : instance ? head.Name[1..] : head.Name;
                return DotNet.DeclaredSignature(type, member, instance, call.Count - 1 - taken, name) is { } signature
                    ? (signature, BindingList.Build([head, .. call.Skip(1 + taken)], call.Position))
                    : null;
            };
            var aliasScope = new Lazy<Environment>(ImportedAliases);
            _typeSource.Constructed = written =>
            {
                // As to the run, an alias of the file's comes first, then a type of the program's, then the language's.
                var expanded = Evaluator.ExpandAliases(written.Name, aliasScope.Value);
                var read = expanded == written.Name ? Named(file, lists, quiet: true)(written) : TypeExpr.Any;
                var type = read switch
                {
                    // Also what an alias of the file's stands for, which was not looked up among the program's types.
                    _ when read.Equals(TypeExpr.Any) => OfNew(Evaluator.ExpandGlobalAliases(expanded)),
                    NamedType { Name: var name } => OfNew(name),
                    _ => read
                };
                return type is null ? null : new(type, $"new {written.Name} makes this");
            };
            _typeSource.Delegates = Delegates;
            _typeSource.StaticResult = call =>
            {
                if (call.First is not Symbol { Package: { } package } head || _reassigned.Contains(head.Name)
                    || Named(file, lists, quiet: true)(new Symbol(package) { Position = head.Position }) is not NamedType { Name: var typeName }
                    || BuiltInType.All.ContainsKey(typeName) || !DotNet.TryFindType(typeName, out var type)
                    || DotNet.StaticResult(type, head.Name, call.Count - 1) is not { } result)
                    return null;
                return new(result, $"{head.ToSyntax()} returns {Unify.Show(result)}");
            };
        }

        // What the file's top-level imports name a .NET type as.
        private Environment ImportedAliases()
        {
            var scope = new Environment();
            foreach (var form in lists.Forms.OfType<List>())
                foreach (var (written, type) in TypeAliases.In(form))
                    TypeAliases.Define(scope, written.Name, type);
            return scope;
        }

        // The .NET type of a name that is not one of Lispish's own.
        private static Type? OfDotNet(string name) =>
            BuiltInType.All.ContainsKey(name) ? null : DotNet.FindTypeOrNull(name);

        // The .NET type that new makes by a name, which may be Lispish's name for it, such as String.
        private static Type? MadeBy(string name) => BuiltInType.Converted(name) ?? OfDotNet(name);

        // What new of a .NET type gives, which is a value of Lispish's where .NET's type has one; null where there is no
        // such type to make.
        private static TypeExpr? OfNew(string written) =>
            MadeBy(written) is { } type && type != typeof(object) && Nullable.GetUnderlyingType(type) is null
                ? new NamedType(BuiltInType.Holding(type) ?? DotNet.NameOf(type))
                : null;

        // The namespaces that the file imports, or null where one may bring extension methods that are not loaded here.
        public string[]? Imports { get; private set; }

        // The name that a head has, where it is not a local's and nothing is set! to it.
        private string? GlobalName(Symbol head) =>
            head.Position.IsKnown && byStart.TryGetValue(_index.Offset(head.Position), out var use)
            && !use.IsLocal && !_reassigned.Contains(use.Name)
                ? use.Name
                : null;

        private void SetUpMembers()
        {
            var imported = new System.Collections.Generic.List<string>(server.Session?.Imports() ?? []);
            var loaded = server.LoadedWith(file).ToList();
            // A file that does not parse may import anything. It is reported where it is asked for.
            if (loaded.Any(f => Diagnostics.FirstError(f.Text) is not null)) return;
            foreach (var space in lists.Forms.Concat(loaded.SelectMany(f => new SourceLists(f.Text).Forms))
                         .SelectMany(ImportedAlone).Distinct())
            {
                // A type brings no extension methods. What is not loaded here may be a namespace that the run loads.
                if (DotNet.Children(space).Count > 0) imported.Add(space);
                else if (!DotNet.TryFindType(space, out _)) return;
            }

            if (!imported.All(n => n == "System" || n.StartsWith("System.", StringComparison.Ordinal))) return;
            var namespaces = imported.ToArray();
            Imports = namespaces;
            _typeSource.MemberResult = call =>
            {
                if (call.First is not Symbol head || _reassigned.Contains(head.Name)) return null;
                var result = !DotNet.IsMemberName(head.Name) ? WalkChain(head, call.Count - 1)
                    : call.Count > 1 && Inference.TypeOf(call[1]) is { } target
                      && DotNet.ExactTypes(target.Type) is { } types
                        ? DotNet.MemberResult(types, head.Name[1..], call.Count - 2, namespaces)
                        : null;
                return result is null ? null : new(result, $"{head.Name} returns {Unify.Show(result)}");
            };
        }

        // What a chain such as text.Length gives, called with a number of arguments, where the type of the name that
        // it starts from is known. A link that no value of its type can be bound to ends it, and is said to "refused".
        public TypeExpr? WalkChain(Symbol symbol, int arguments,
            Action<TypeExpr, Type[], string, int, DotNet.MemberRefusal>? refused = null)
        {
            if (Imports is not { } imports || symbol.Package is not null || !Evaluator.MayBeChain(symbol)
                || Evaluator.DotParts(symbol.Name.TrimStart('?')) is not { Count: > 1 } parts
                || _reassigned.Contains(parts[0].Text)
                // A name that is itself defined is that, as it is to the run.
                || file.Named(symbol.Name).Any()
                || symbol.Position.IsKnown && resolver.Resolve(_index.Offset(symbol.Position)) is { Declaration: not null })
                return null;
            var type = KnownAs(new Symbol(parts[0].Text) { Position = symbol.Position })?.Type;
            var mayBeNil = false;
            var first = 1;
            if (type is null && StaticStart(parts) is var (owner, member))
            {
                type = DotNet.StaticValueResult(owner, parts[member].Text, member == parts.Count - 1 ? arguments : 0);
                first = member + 1;
            }

            for (var i = first; i < parts.Count && type is not null; i++)
            {
                if (DotNet.ExactTypes(type) is not { } types) return null;
                mayBeNil |= (symbol.Name[0] == '?' || parts[i - 1].Safe) && TypeSubstitution.WithoutNil(type) != type;
                var count = i == parts.Count - 1 ? arguments : 0;
                if (DotNet.Refuses(types, parts[i].Text, count, imports) is { } why)
                {
                    refused?.Invoke(type, types, parts[i].Text, count, why);
                    return null;
                }

                type = DotNet.MemberResult(types, parts[i].Text, count, imports);
            }

            return type is not null && mayBeNil ? TypeSubstitution.Union(type, TypeExpr.Nil) : type;
        }

        // What each (import name) names, wherever it is written.
        private static IEnumerable<string> ImportedAlone(SExprBase code)
        {
            if (code is not List { IsEmpty: false } list) return [];
            return list is { Count: 2, First: Symbol { Name: "import" } } && list[1] is Symbol { Package: null } name
                ? [name.Name]
                : list.SelectMany(ImportedAlone);
        }

        private void SetUpReports()
        {
            void JudgedWith(string title, string code, string message, SourcePosition at, string label, Inferred origin, string hint) =>
                Emit(new Diagnostic(title)
                {
                    Primary = new Label(at, label),
                    Secondary = origin.At.IsKnown && origin.Why is not null ? [new Label(origin.At, origin.Why)] : [],
                    Text = message,
                    Hint = hint
                }, at, message, code);

            _typeSource.Raises = (site, given, wanted, fromLookup) => judgements.Raised(site, given, wanted, fromLookup);
            _typeSource.Report = (message, at, label, origin, hint, raised) =>
                JudgedWith(Evaluator.TitleOf(raised), CodeOf(raised), message, at, label, origin, hint);
            _typeSource.MayLackKey = (message, at, label, origin, hint) =>
            {
                if (Policy.Asks(Question.SomeCasesLackKey)) JudgedWith("Unknown field", "strict", message, at, label, origin, hint);
            };
        }
    }
}
