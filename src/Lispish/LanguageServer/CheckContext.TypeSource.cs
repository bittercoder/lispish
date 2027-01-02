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

        private bool IsLocal(Symbol name) =>
            name.Position.IsKnown && byStart.TryGetValue(_index.Offset(name.Position), out var use) && use.IsLocal;

        // Whether a local, or a definition of the program's own, has the name. A record's predicate is neither.
        private bool Redefined(Symbol name)
        {
            if (IsLocal(name)) return true;
            var origin = file.Named(name.Name).Any() ? file : server._crossFile.OriginOf(file, name.Name)?.File;
            if (origin is null) return false;
            var source = origin == file ? lists : new SourceLists(origin.Text);
            return origin.Named(name.Name).Any(d => source.At(d.Start) is { First: Symbol head }
                // A type's definition makes its predicate, and any other form that names it defines another.
                && Evaluator.Unprefixed(head.Name) is not ("defrecord" or "defunion"));
        }

        private List? DefinitionOf(Symbol name) =>
            !IsLocal(name) && file.Named(name.Name).Take(2).ToList() is [{ Broken: false } definition]
            && lists.At(definition.Start) is { First: Symbol head } form
            && DefinitionHeads.IsDefn(Evaluator.Unprefixed(head.Name))
                ? form
                : null;

        private void SetUpNames()
        {
            _typeSource.Declared = symbol => DeclaredAs(symbol) is { } declared
                ? new Inferred(declared.Type, $"{symbol.Name} is declared {declared.Written}", declared.At)
                    { Declaration = declared, OwnChoices = true }
                : symbol.Name.Split('.') is [var owner, var property]
                    && Property(new Symbol(owner) { Position = symbol.Position }, property) is { } held
                    ? held
                    : WalkChain(symbol, 0) is { } read
                    ? new(read, $"{symbol.Name} gives {Unify.Show(read)}")
                    : OfSession(symbol) ?? OfDefinitions(symbol) ?? OfLanguage(symbol);
            _typeSource.DeclaredAs = DeclaredAs;
            _typeSource.Property = Property;
            _typeSource.IsMacro = head =>
                head.Position.IsKnown && byStart.TryGetValue(_index.Offset(head.Position), out var use) && !use.IsLocal
                && CalleeOnce(use.Name) is { Macro: true };
            _typeSource.BindingOf = DeclarationOf;
            _typeSource.IsRedefined = Redefined;
            _typeSource.DefinitionOf = DefinitionOf;
            // Asked of every call, so remembered by name.
            var languages = Remembered(name => !file.Named(name).Any() && server._crossFile.OriginOf(file, name) is null);
            _typeSource.IsLanguage = head =>
                !IsLocal(head) && languages(head.Name);
            var byName = file.Definitions.Where(d => d.SymbolKind != 6).GroupBy(d => d.Name)
                .SelectMany(named => AsOne(lists, [.. named])).ToLookup(d => d.Name, StringComparer.Ordinal);
            var results = new Dictionary<string, Inferred?>(StringComparer.Ordinal);
            var seenCycles = new HashSet<string>(StringComparer.Ordinal);
            var awaited = new Dictionary<string, Inferred?>(StringComparer.Ordinal);
            SExprBase? BodyHere(string name) => Body(byName[name], lists);
            (SExprBase? Body, bool Async) EitherBody(string name) =>
                BodyHere(name) is { } body ? (body, false) : (Body(byName[name], lists, async: true), true);
            Inferred? Given(string name, Inferred? gives)
            {
                if (gives is null || gives.Type.Equals(TypeExpr.Any) || gives.Type is NamedType { Name: "Nothing" })
                    return null;
                var type = SumTypes.Widened(gives.Type);
                return new(type, $"{name} gives {Unify.Show(type)}");
            }

            // The name of the definition that a call is of, where it is one whose result can be worked out.
            string? Defined(Symbol head) =>
                head.Position.IsKnown && byStart.TryGetValue(_index.Offset(head.Position), out var use)
                && !use.IsLocal && !IsAssigned(head)
                    ? use.Name
                    : null;

            // Which functions mention which, and the other way about, read once for all that is asked.
            (ILookup<string, string> To, ILookup<string, string> From)? edges = null;
            (ILookup<string, string> To, ILookup<string, string> From) Edges()
            {
                if (edges is { } read) return read;
                var mentions = byName.Select(group => group.Key)
                    .SelectMany(from => EitherBody(from).Body is { } body
                        ? SymbolsIn(body).Distinct().Where(byName.Contains).Select(to => (From: from, To: to))
                        : [])
                    .ToList();
                edges = (mentions.ToLookup(m => m.From, m => m.To, StringComparer.Ordinal),
                    mentions.ToLookup(m => m.To, m => m.From, StringComparer.Ordinal));
                return edges.Value;
            }

            // The names that lead from a name and back to it.
            HashSet<string> CycleOf(string name)
            {
                static HashSet<string> Reached(string start, ILookup<string, string> next)
                {
                    var reached = new HashSet<string>(StringComparer.Ordinal);
                    var left = new System.Collections.Generic.Stack<string>([start]);
                    while (left.TryPop(out var from))
                        foreach (var to in next[from])
                            if (reached.Add(to))
                                left.Push(to);
                    return reached;
                }

                var cycle = Reached(name, Edges().To);
                if (cycle.Count > 0) cycle.IntersectWith(Reached(name, Edges().From));
                return cycle;
            }

            bool IsGeneric(string name) => CalleeOnce(name) is var (closure, _) && closure.TypeVariables.Count > 0;

            // The results of functions that call themselves or each other are a fixed point: a result is first assumed to
            // be nothing, and what the bodies give under an assumption is assumed next. An assumption that the bodies give
            // back is true of every call that returns.
            void SolveCycle(string name)
            {
                if (!seenCycles.Add(name)) return;
                var cycle = CycleOf(name);
                if (cycle.Count == 0) return;
                seenCycles.UnionWith(cycle);
                var members = cycle.Order(StringComparer.Ordinal)
                    .Select(member => (Name: member, Kind: EitherBody(member)))
                    .Select(m => (m.Name, m.Kind.Async, m.Kind.Body))
                    .ToList();
                if (members.Any(m => m.Body is null || _reassigned.Contains(m.Name))) return;

                var assumed = members.Select(_ => (Inferred?)new Inferred(new NamedType("Nothing"))).ToList();
                var held = false;
                for (var i = 0; i < members.Count; i++) Assume(members[i], assumed[i]);
                // A type passes at least one function further round the cycle in each round.
                for (var round = 0; !held && round < members.Count + 3; round++)
                {
                    held = true;
                    for (var i = 0; i < members.Count; i++)
                    {
                        // Typed apart, as what is assumed here is not what these calls give anywhere else.
                        var given = Inference.Assuming(() => TypeOf(members[i].Body!) is { } found
                            ? new Inferred(SumTypes.Widened(found.Type)) : null);
                        held &= Equals(given?.Type, assumed[i]?.Type);
                        Assume(members[i], assumed[i] = given);
                    }
                }

                for (var i = 0; i < members.Count; i++)
                {
                    var (member, async, _) = members[i];
                    var found = held ? Given(member, assumed[i]) : null;
                    // A type variable says nothing of what an await of this call gives.
                    if (async && (IsGeneric(member) || found is not null && Unify.HasVariables(found.Type))) found = null;
                    Assume(members[i], found);
                }

                void Assume((string Name, bool Async, SExprBase? Body) member, Inferred? type) =>
                    (member.Async ? awaited : results)[member.Name] = type;
            }

            _typeSource.ResultOf = head =>
            {
                if (Defined(head) is not { } called) return null;
                if (byName[called].Any()) SolveCycle(called);
                if (results.TryGetValue(called, out var known)) return known;
                // A function in terms of itself gives nothing that is known from that call.
                results[called] = null;
                var origin = OriginHere(called);
                var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, called);
                // What a module that ships with Lispish gives is in its types, not in how it is written.
                if (origin?.File.IsBuiltIn == true) return null;
                if (!byName[called].Any() && ProtocolCall(called, defining, own) is { } declared)
                    return results[called] = declared;
                var gives = origin is null && !byName[own].Any() ? server.ResultInSession(own)
                    : defining.Uri != file.Uri ? server.ResultElsewhere(defining, own)
                    : BodyHere(own) is { } body ? TypeOf(body)
                    : null;
                return results[called] = Given(called, gives);
            };
            _typeSource.AwaitedOf = head =>
            {
                if (Defined(head) is not { } called) return null;
                if (byName[called].Any()) SolveCycle(called);
                if (awaited.TryGetValue(called, out var known)) return known;
                awaited[called] = null;
                var origin = server._crossFile.OriginOf(file, called);
                if (origin?.File.IsBuiltIn == true) return null;
                var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, called);
                var gives = defining.Uri != file.Uri ? server.ResultElsewhere(defining, own, async: true)
                    : Body(byName[own], lists, async: true) is { } body ? TypeOf(body)
                    : null;
                // A type variable says nothing of what this call gives.
                return awaited[called] = gives is not null && Unify.HasVariables(gives.Type) ? null : Given(called, gives);
            };
            _typeSource.FrameVerb = head =>
                IsLocal(head) || file.Named(head.Name).Any()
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

        private static IEnumerable<string> SymbolsIn(SExprBase code) => SymbolsWithin(code).Select(s => s.Name);

        private static IEnumerable<Symbol> SymbolsWithin(SExprBase code) => code switch
        {
            Symbol symbol => [symbol],
            List list => list.SelectMany(SymbolsWithin),
            _ => Evaluator.ItemsIn(code).SelectMany(SymbolsWithin)
        };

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
            _typeSource.DotNetCall = DotNetSignature;
            _typeSource.Constructed = written =>
            {
                // Nothing is made where the run rejects new of a record, which is reported on its own.
                if (RecordCalled(written.Name) is not null && !DotNet.TryFindType(written.Name, out _)) return null;
                var read = Meant(written, out var alias);
                var type = read switch
                {
                    // Also what an alias of the file's stands for, which was not looked up among the program's types.
                    _ when read.Equals(TypeExpr.Any) => OfNew(Evaluator.ExpandGlobalAliases(alias ?? written.Name)),
                    NamedType { Name: var name } => OfNew(name),
                    _ => read
                };
                return type is null ? null : new(type, $"new {written.Name} makes this")
                    { DotNetHeld = type is NamedType { Name: var made } && made.Contains('.') };
            };
            _typeSource.Delegates = Delegates;
            _typeSource.StaticResult = call =>
            {
                if (call.First is not Symbol { Package: { } package } head || IsAssigned(head)
                    || DotNetNamed(new Symbol(package) { Position = head.Position }) is not { } type
                    || DotNet.StaticResult(type, head.Name, call.Count - 1) is not { } result)
                    return null;
                return new(result, $"{head.ToSyntax()} returns {Unify.Show(result)}") { DotNetHeld = IsSequenceOfDotNet(result) };
            };
        }

        private static bool IsSequenceOfDotNet(TypeExpr result) => TypeSubstitution.WithoutNil(result) is NamedType { Name: "Seq" };

        // What a protocol says that its function of a name returns, which every call of it is held to.
        private Inferred? ProtocolCall(string function, FileInfo declaring, string own)
        {
            var source = declaring.Uri == file.Uri ? lists : server.Parsed(declaring);
            if (server.ProtocolResult(declaring, source, own) is not { } written) return null;
            // The type is written in the names of the file that declares the protocol.
            var type = Read(written, Named(declaring, source, quiet: true)).Type;
            return type.Equals(TypeExpr.Any) || Unify.HasVariables(type)
                ? null
                : new(type, $"{function} returns {Unify.Show(type)}");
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
            && !use.IsLocal && !IsAssigned(head)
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
                else if (!IsType(space)) return;
            }

            if (!imported.All(n => n == "System" || n.StartsWith("System.", StringComparison.Ordinal))) return;
            var namespaces = imported.ToArray();
            Imports = namespaces;
            _typeSource.MemberResult = call =>
            {
                if (call.First is not Symbol head || IsAssigned(head)) return null;
                var result = !DotNet.IsMemberName(head.Name) ? WalkChain(head, call.Count - 1)
                    : call.Count > 1 && Inference.TypeOf(call[1]) is { } target
                        ? DotNet.ExactTypes(target.Type) is { } types
                            ? DotNet.MemberResult(types, head.Name[1..], call.Count - 2, namespaces)
                            : call.Count == 2 ? DotNet.FixedPropertyResult(target.Type, head.Name[1..]) : null
                        : null;
                return result is null ? null
                    : new(result, $"{head.Name} returns {Unify.Show(result)}") { DotNetHeld = IsSequenceOfDotNet(result) };
            };
        }

        // What a chain such as text.Length gives, called with a number of arguments, where the type of the name that
        // it starts from is known. A link that no value of its type can be bound to ends it, and is said to "refused".
        public TypeExpr? WalkChain(Symbol symbol, int arguments,
            Action<TypeExpr, Type[], string, int, DotNet.MemberRefusal>? refused = null)
        {
            if (Imports is not { } imports || symbol.Package is not null || !Evaluator.MayBeChain(symbol)
                || Evaluator.DotParts(symbol.Name.TrimStart('?')) is not { Count: > 1 } parts
                || IsAssigned(new Symbol(parts[0].Text) { Position = symbol.Position })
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
                mayBeNil |= (symbol.Name[0] == '?' || parts[i - 1].Safe) && TypeSubstitution.WithoutNil(type) != type;
                if (DotNet.ExactTypes(type) is not { } types)
                {
                    type = i == parts.Count - 1 && arguments > 0 ? null : DotNet.FixedPropertyResult(type, parts[i].Text);
                    continue;
                }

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

        // A generic type is imported by its name alone, which .NET has with its count of type arguments.
        private static bool IsType(string name) =>
            DotNet.TryFindType(name, out _)
            || Enumerable.Range(1, 8).Any(arity => DotNet.TryFindType($"{name}`{arity}", out _));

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
            void JudgedWith(string title, string code, string message, SourcePosition at, string label, Inferred origin, string hint,
                string? headline = null) =>
                Emit(new Diagnostic(title)
                {
                    Headline = headline,
                    Primary = new Label(at, label),
                    Secondary = origin.At.IsKnown && origin.Why is not null ? [new Label(origin.At, origin.Why)] : [],
                    Text = message,
                    Hint = hint
                }, at, message, code);

            _typeSource.Raises = (site, given, wanted, fromLookup, declared) =>
                judgements.Raised(site, given, wanted, fromLookup, declared);
            _typeSource.Report = (message, at, label, origin, hint, raised, headline) =>
                JudgedWith(Evaluator.TitleOf(raised), CodeOf(raised), message, at, label, origin, hint, headline);
            _typeSource.MayLackKey = (message, at, label, origin, hint) =>
            {
                if (Policy.Asks(Question.SomeCasesLackKey)) JudgedWith("Unknown field", "strict", message, at, label, origin, hint);
            };
        }
    }
}
