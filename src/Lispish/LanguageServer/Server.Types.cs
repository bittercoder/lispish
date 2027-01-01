namespace Lispish.LanguageServer;

// The values that declared types refuse, as far as that can be told from the text: a literal, a name of a declared type,
// and a name of no type. Where which function is called is not certain, nothing is said.
internal sealed partial class Server
{
    /// <summary>The scope of a session whose definitions the text may use, as (check ...) at a REPL asks of.</summary>
    private Environment? Session { get; init; }

    // With a question, nothing is judged: it is put to what was read, and its answer given.
    private Inferred? WrongTypes(FileInfo file, string text, SourceLists lists, Syntax syntax,
        Dictionary<int, SymbolResolver.Use> byStart, SymbolResolver resolver, Spans opaque, ProgramNames names,
        List<Finding> findings, HashSet<(TextRange, string, string)> seen, Dictionary<int, TypeExpr> worked,
        Func<Inference, SourceLists, Inferred?>? question = null)
    {
        // The names whose types say more than the value written beside them.
        var obvious = new HashSet<int>();
        var index = new TextIndex(text);
        var constraints = JudgingConstraints(file, text, lists);
        Func<string, Constraint?> constraint = name => constraints.GetValueOrDefault(name);
        var programs = new Dictionary<string, Dictionary<string, TypeExpr>>();
        var declaredAt = new Dictionary<int, DeclaredParameter>();
        var parametersAt = new Dictionary<int, TypeExpr>();
        // The types of the properties and fields that the first parameter of a member has, by where it is declared.
        var selves = new Dictionary<int, IReadOnlyDictionary<string, TypeExpr>>();
        // Where each such name can be written before a dot, which the resolver does not follow to its declaration.
        var chains = new System.Collections.Generic.List<(TextRange Member, string Name, int Declaration)>();
        var reassigned = new HashSet<string>(resolver.Calls
            .Where(c => c.Form is { Count: > 1, First: Symbol { Name: "set!" } } && c.Form[1] is Symbol)
            .Select(c => ((Symbol)c.Form[1]).Name));

        var libraries = new Dictionary<string, CallSignature?>(StringComparer.Ordinal);
        var made = new Dictionary<string, CallSignature?>(StringComparer.Ordinal);
        HashSet<string>? members = null;

        var callees = new Dictionary<string, (ClosureValue Closure, bool Macro)?>(StringComparer.Ordinal);
        var typeSource = new TypeSource();
        var called = new Dictionary<string, RecordStaticType?>(StringComparer.Ordinal);
        // A question is of the types alone, whatever mode its file is in.
        var strict = question is null && SeverityOf("strict", Error) > 0 && IsStrict(file, text, lists);
        var inference = new Inference(typeSource) { Reassigned = reassigned, Strict = strict };

        void Emit(Diagnostic diagnostic, SourcePosition position, string detail, string code)
        {
            if (SeverityOf(code, Error) is not (> 0 and var severity)) return;
            var found = Diagnostics.From(text, diagnostic, position, detail, severity, code);
            if (seen.Add((found.Range, found.Message, code))) findings.Add(found);
        }

        void Report(EvalException error) => Emit(error.Diagnostic, error.Position, error.Detail, "wrong-type");

        // Reads a written type for what is wrong with it that reading it in passing does not say: an intersection that
        // nothing can be, and anything at all with a computed type.
        void Judge(SExprBase written, bool computed)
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

        void Spelled(Symbol written, string spelled)
        {
            var start = index.Offset(written.Position);
            var range = new TextRange(start, start + written.Name.Length);
            var message = $"write {spelled} for {written.Name}, which is C#'s name for it";
            if (SeverityOf("type-spelling", Warning) is not (> 0 and var severity) || !seen.Add((range, message, "type-spelling"))) return;
            findings.Add(new Finding(range, severity, "type-spelling", message)
            {
                Fixes = [new DocumentFix($"Write {spelled}", Confidence.Certain, [(range.Start, range.End, spelled)])]
            });
        }

        // Judged once every name is bound.
        var writtenResults = new System.Collections.Generic.List<(ClosureValue Closure, List Form, SExprBase Last)>();
        // Those that give a type variable, of which a case of a match may say what it is.
        var variableResults = new System.Collections.Generic.List<(ClosureValue Closure, List Form, List Last)>();
        // Those that return a type variable, which only a value of it can be.
        var genericResults = new System.Collections.Generic.List<(ClosureValue Closure, SExprBase Last)>();
        var definitions = new System.Collections.Generic.List<(Symbol Name, List Form)>();

        // Each definition of the document, for the names of its types and its defaults.
        foreach (var (written, _, _, _) in resolver.Calls)
        {
            if (!written.Position.IsKnown) continue;
            var start = index.Offset(written.Position);
            var range = new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
            if (opaque.Holds(range) || lists.At(start) is not { } form) continue;
            form = MetaClause.TakeDef(form).Left;

            if (form is { Count: 3, First: Symbol { Name: "def" } } && form[1] is List annotated
                && TypeSyntax.IsAnnotated(annotated) && annotated[annotated.Count - 2] is KeywordValue
                && TypeSyntax.Split(annotated) is (Symbol name, var type))
            {
                if (Evaluator.UnfitDefinition(name, type, form[2], Named(file, lists, unknown: true), constraint) is { } wrong)
                    Report(wrong);
                // A value that is not written out is judged by what it is known to be.
                else if (!TypeSyntax.IsLiteral(form[2]) && form[2] is Symbol or List)
                    definitions.Add((name, form));
                if (resolver.Resolve(index.Offset(name.Position)) is not null
                    && Evaluator.ReadWithoutRunning(name.Name, BindingList.Build([annotated], default),
                        Named(file, lists), constraints: constraint) is { Types.Each: [{ } defined] })
                    declaredAt[index.Offset(name.Position)] = defined;
                continue;
            }

            // Read only for how its fields' types are written; the form's own check says what is wrong with it.
            if (form is { Count: >= 3, First: Symbol { Name: "defrecord" } })
                foreach (var field in form.Skip(2).OfType<VectorValue>().SelectMany(v => BindingList.Items(v)!)
                             .OfType<List>().Where(TypeSyntax.IsAnnotated))
                {
                    try
                    {
                        TypeSyntax.Read(TypeSyntax.Split(field).Type, Named(file, lists));
                    }
                    catch (EvalException)
                    {
                    }
                }

            if (form is { Count: >= 3, First: Symbol { Name: "deftype" } })
            {
                try
                {
                    // Read only for the names that no type has, which are reported as they are found.
                    var (declared_, _, aliased_, _) = Evaluator.ReadDeftype(form);
                    var variables = GenericName.Split(declared_.Name).Variables;
                    var others = Named(file, lists, unknown: true);
                    TypeSyntax.Read(aliased_, symbol => variables.Contains(symbol.Name) ? new TypeVariable(symbol.Name) : others(symbol));
                }
                catch (EvalException)
                {
                    // The shape of the form is reported by the form's own check.
                }

                continue;
            }

            if (Function(file, lists, form, unknown: true) is not var (closure, parameters)) continue;
            // A macro's body is what makes the code, not what a call of it gives.
            if (form.First is Symbol { Name: var definer } && Evaluator.Unprefixed(definer) != "defmacro"
                && Evaluator.UnfitResult(closure, form.Last()) is { } result)
                Report(result);
            foreach (var wrong in Evaluator.UnfitDefaults(closure)) Report(wrong);
            var body = form is { Count: 3 } && form[2] is List lambda && form.First is Symbol { Name: var def }
                && DefinitionHeads.IsDefine(Evaluator.Unprefixed(def)) && form[1] is Symbol ? lambda : form;
            if (closure is { Returns: { Type: not MatchType } returns }
                && !Unify.HasVariables(returns.Type)
                && body.Last() is (Symbol or List or VectorValue or SetValue or MapValue) and var last
                && !(body.First is Symbol { Name: var macro } && Evaluator.Unprefixed(macro) == "defmacro"))
                writtenResults.Add((closure, body, last));
            if (closure is { Returns.Type: TypeVariable }
                && !(body.First is Symbol { Name: var maker } && Evaluator.Unprefixed(maker) == "defmacro"))
                genericResults.Add((closure, body.Last()));
            if (closure is { Returns.Type: TypeVariable } && body.Last() is List branching)
                variableResults.Add((closure, body, branching));
            if (closure.Types is null) continue;
            foreach (var parameter in parameters.OfType<List>().Where(TypeSyntax.IsAnnotated))
            {
                var bare = TypeSyntax.Split(parameter).Parameter;
                if ((bare is List { IsEmpty: false } pair ? pair.First : bare) is Symbol symbol && symbol.Position.IsKnown
                    && closure.Parameters.IndexOf(symbol.Name) is >= 0 and var at && closure.Types?.Each[at] is { } declared
                    // Within the body the rest parameter is a sequence, and its type is that of each item.
                    && !(closure.IsVariadic && at == closure.Required + closure.OptionalCount))
                {
                    declaredAt[index.Offset(symbol.Position)] = declared;
                    parametersAt[index.Offset(symbol.Position)] = declared.Type;
                }
            }
        }

        // What is declared of a name, or of what a call gives.
        DeclaredParameter? DeclaredAs(SExprBase given)
        {
            if (given is List { IsEmpty: false, First: Symbol head } made)
            {
                if (!made.Position.IsKnown || !byStart.TryGetValue(index.Offset(head.Position), out var use)
                    || use.IsLocal || reassigned.Contains(use.Name))
                    return null;
                if (!callees.TryGetValue(use.Name, out var found)) callees[use.Name] = found = Callee(use.Name);
                // An async function gives a task, not what it declares.
                return found is var (function, _) && !function.IsAsync && function.TypeVariables.Count == 0
                    ? ResultOf(function, made)
                    : null;
            }

            if (given is not Symbol symbol) return null;
            if (!symbol.Position.IsKnown || reassigned.Contains(symbol.Name)
                || resolver.Resolve(index.Offset(symbol.Position)) is not { } resolution
                || resolution.Occurrences.Count(o => o.IsDeclaration) != 1)
                return null;
            return declaredAt.GetValueOrDefault(resolution.Declaration!.Range.Start);
        }

        // What match is told when it runs, which assigning the parameter does not change.
        TypeExpr? ParameterDeclared(SExprBase given) =>
            given is Symbol { Position.IsKnown: true } symbol
            && resolver.Resolve(index.Offset(symbol.Position)) is { Declaration: { } declaration }
                ? parametersAt.GetValueOrDefault(declaration.Range.Start)
                : null;

        // What is declared, or else what can be worked out. Where a test narrows a name, what is worked out says more.
        DeclaredParameter? KnownAs(SExprBase given) => (given is Symbol named && inference.Narrows(named) ? null : DeclaredAs(given))
            ?? (inference.TypeOf(given) is not { } found ? null
                : found.Matched ? new DeclaredParameter("it", found.Type, found.Type.ToString(), default) { Matched = true }
                : new DeclaredParameter("it", found.Type, Unify.Show(found.Type), found.At) { Why = found.Why ?? "it is this" });

        typeSource.Declared = symbol => DeclaredAs(symbol) is { } declared
            ? new Inferred(declared.Type, $"{symbol.Name} is declared {declared.Written}", declared.At)
            : symbol.Name.Split('.') is [var owner, var property]
                && Property(new Symbol(owner) { Position = symbol.Position }, property) is { } held
                ? held
                : OfSession(symbol);
        typeSource.Property = Property;
        typeSource.IsMacro = head =>
            head.Position.IsKnown && byStart.TryGetValue(index.Offset(head.Position), out var use) && !use.IsLocal
            && (callees.TryGetValue(use.Name, out var known) ? known : callees[use.Name] = Callee(use.Name)) is { Macro: true };
        typeSource.BindingOf = DeclarationOf;
        // Asked of every call, so remembered by name.
        var languages = Remembered(name => file.Definitions.All(d => d.Name != name) && _crossFile.OriginOf(file, name) is null);
        typeSource.IsLanguage = head =>
            !(head.Position.IsKnown && byStart.TryGetValue(index.Offset(head.Position), out var use) && use.IsLocal)
            && languages(head.Name);
        var results = new Dictionary<string, Inferred?>(StringComparer.Ordinal);
        var byName = file.Definitions.Where(d => d.SymbolKind != 6).ToLookup(d => d.Name, StringComparer.Ordinal);
        typeSource.ResultOf = head =>
        {
            if (!head.Position.IsKnown || !byStart.TryGetValue(index.Offset(head.Position), out var use)
                || use.IsLocal || reassigned.Contains(use.Name))
                return null;
            if (results.TryGetValue(use.Name, out var known)) return known;
            // A function in terms of itself gives nothing that is known from that call.
            results[use.Name] = null;
            var origin = _crossFile.OriginOf(file, use.Name);
            var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, use.Name);
            // What a module that ships with Lispish gives is in its types, not in how it is written.
            if (origin?.File.IsBuiltIn == true) return null;
            var gives = origin is null && !byName[own].Any() ? ResultInSession(own)
                : defining.Uri != file.Uri ? ResultElsewhere(defining, own)
                : Body(byName[own], lists) is { } body ? inference.TypeOf(body)
                : null;
            return results[use.Name] = gives is null || gives.Type.Equals(TypeExpr.Any) || gives.Type is NamedType { Name: "Nothing" }
                ? null
                : new(SumTypes.Widened(gives.Type), $"{use.Name} gives {Unify.Show(SumTypes.Widened(gives.Type))}");
        };
        typeSource.FrameVerb = head =>
            head.Position.IsKnown && byStart.TryGetValue(index.Offset(head.Position), out var use) && use.IsLocal
            || file.Definitions.Any(d => d.Name == head.Name)
                ? null
                // What a session has required, the text of a line need not.
                : FrameVerbNames.Named(head.Name, file.Requires,
                    name => Session is null ? null : Evaluator.LibraryNameIn(Session, name));
        typeSource.UnknownColumn = (message, at, label, hint, name, near, origin) => Emit(new Diagnostic("Unknown column")
        {
            Primary = new Label(at, label),
            Text = message,
            Hint = hint,
            Fixes = FixEdits.Renames(at, name, near)
        }, at, message, "unknown-column");
        var shapes = FormsInText.Of(text, FormsFor(file), syntax);
        typeSource.ShapeOf = head =>
            head.Position.IsKnown && byStart.TryGetValue(index.Offset(head.Position), out var use) && !use.IsLocal
                ? shapes.Find(use.Name)
                : null;
        typeSource.ReadType = (written, variables) =>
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
        typeSource.CalleeOf = head =>
        {
            if (!head.Position.IsKnown || !byStart.TryGetValue(index.Offset(head.Position), out var use)
                || use.IsLocal || reassigned.Contains(use.Name))
                return null;
            if (Records().GetValueOrDefault(use.Name) is RecordStaticType record)
                return new Callable.Constructor(record);
            if (!callees.TryGetValue(use.Name, out var found)) callees[use.Name] = found = Callee(use.Name);
            if (found is var (closure, macro)) return macro ? null : new Callable.Program(closure);
            if (Made(use.Name) is { } made) return new Callable.Library(made);
            var library = LibraryOnce(use.Name);
            return library is null || !LibraryClaims ? null : new Callable.Library(library);
        };
        typeSource.DotNetCall = call =>
        {
            if (call.First is not Symbol head || reassigned.Contains(head.Name)) return null;
            var instance = head.Package is null && DotNet.IsMemberName(head.Name);
            var made = head is { Package: null, Name: "new" } && typeSource.IsLanguage(head);
            if (head.Package is null && !instance && !made) return null;
            var taken = made || instance ? 1 : 0;
            if (call.Count <= taken) return null;
            var written = head.Package is { } package ? new Symbol(package) { Position = head.Position }
                : made ? call[1] as Symbol
                // The receiver's type is what is declared of it, or the class that it is made of on the spot.
                : call[1] is List { Count: > 1, First: Symbol { Name: "new" } } constructed ? constructed[1] as Symbol
                : inference.TypeOf(call[1])?.Type is NamedType { Arguments.Count: 0 } of ? new Symbol(of.Name)
                : null;
            if (written is null
                || Named(file, lists, quiet: true)(written) is not NamedType { Name: var typeName }
                || BuiltInType.All.ContainsKey(typeName) || !DotNet.TryFindType(typeName, out var type))
                return null;
            var name = made ? $"new {DotNet.NameOf(type)}" : head.ToSyntax();
            var member = made ? "new" : instance ? head.Name[1..] : head.Name;
            return DotNet.DeclaredSignature(type, member, instance, call.Count - 1 - taken, name) is { } signature
                ? (signature, BindingList.Build([head, .. call.Skip(1 + taken)], call.Position))
                : null;
        };
        typeSource.StaticResult = call =>
        {
            if (call.First is not Symbol { Package: { } package } head || reassigned.Contains(head.Name)
                || Named(file, lists, quiet: true)(new Symbol(package) { Position = head.Position }) is not NamedType { Name: var typeName }
                || BuiltInType.All.ContainsKey(typeName) || !DotNet.TryFindType(typeName, out var type)
                || DotNet.StaticResult(type, head.Name, call.Count - 1) is not { } result)
                return null;
            return new(result, $"{head.ToSyntax()} returns {Unify.Show(result)}");
        };
        void Judged(string title, string code, string message, SourcePosition at, string label, Inferred origin, string hint) =>
            Emit(new Diagnostic(title)
            {
                Primary = new Label(at, label),
                Secondary = origin.At.IsKnown && origin.Why is not null ? [new Label(origin.At, origin.Why)] : [],
                Text = message,
                Hint = hint
            }, at, message, code);

        typeSource.Report = (message, at, label, origin, hint) =>
            Judged("Wrong type", "wrong-type", message, at, label, origin, hint);
        typeSource.ReportStrict = (message, at, label, origin, hint) =>
        {
            if (strict) Judged("Unknown field", "strict", message, at, label, origin, hint);
        };

        int? DeclarationOf(Symbol symbol) =>
            symbol.Position.IsKnown && !reassigned.Contains(symbol.Name)
            && resolver.Resolve(index.Offset(symbol.Position)) is { } resolution
            && resolution.Occurrences.Count(o => o.IsDeclaration) == 1
                ? resolution.Declaration!.Range.Start
                : null;

        Dictionary<string, TypeExpr> Records() => TypesIn(file, lists);

        Dictionary<string, TypeExpr> TypesIn(FileInfo from, SourceLists source)
        {
            if (!programs.TryGetValue(from.Uri, out var types))
                programs[from.Uri] = types = TypesOf(from, source, constraints: constraints);
            return types;
        }

        // What a name of the session holds, where the text binds nothing by it.
        Inferred? OfSession(Symbol symbol) =>
            Session is not null && DeclarationOf(symbol) is null && !reassigned.Contains(symbol.Name)
            && file.Definitions.All(d => d.Name != symbol.Name) && Evaluator.TypeOfName(symbol.Name, Session) is { } type
                ? new(type)
                : null;

        // The calls that are judged, with the list that each was read as.
        var judged = new System.Collections.Generic.List<(List Form, bool HeadIsLocal, bool IsStep, TextRange Span)>();
        foreach (var (written, headIsLocal, isStep, _) in resolver.Calls)
        {
            if (!written.Position.IsKnown) continue;
            var start = index.Offset(written.Position);
            var span = new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
            if (!opaque.Holds(span) && lists.At(start) is { IsEmpty: false } read) judged.Add((read, headIsLocal, isStep, span));
        }

        // The members of types are written as calls are, and what their parameters take is declared.
        var headers = new HashSet<int>();
        var metadata = new Spans();
        var bodies = new System.Collections.Generic.List<Member>();
        var baseCalls = new HashSet<List>(ReferenceEqualityComparer.Instance);
        foreach (var (form, headIsLocal, _, _) in judged)
            if (!headIsLocal && form.First is Symbol { Name: var word } definer && MemberForms.Contains(word)
                && typeSource.IsLanguage(definer))
                DeclareMembers(MembersOf(form), word);
        judged.RemoveAll(j => headers.Contains(j.Span.Start) || metadata.Holds(j.Span));

        void DeclareMembers(Members members, string word)
        {
            var quiet = Named(file, lists, quiet: true);
            var form = members.Form;
            var self = word switch
            {
                "defrecord" when form.Count > 1 && form[1] is Symbol record => quiet(record),
                "extend" when form.Count > 1 && form[1] is Symbol extended => quiet(extended),
                _ => TypeExpr.Any
            };
            foreach (var written in members.Metadata)
                if (written.Position.IsKnown)
                {
                    var start = index.Offset(written.Position);
                    metadata.Add(new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1));
                }

            baseCalls.UnionWith(members.BaseCalls);
            var properties = members.Properties.ToDictionary(p => p.Key, p => Read(p.Value, quiet).Type);
            foreach (var member in members.All)
            {
                if (member.Written.Position.IsKnown) headers.Add(index.Offset(member.Written.Position));
                // A method of extend returns what the protocol says that its function does.
                if (word == "extend" && form is { Count: > 2 } && form[2] is Symbol protocol)
                {
                    var (returns, own) = ProtocolResult(file, lists, protocol.Name.Split('/')[^1], member.Name);
                    bodies.Add(member with { Returns = returns, ReturnsElsewhere = !own });
                }
                else bodies.Add(member);
                for (var i = 0; i < member.Parameters.Count; i++)
                {
                    var (name, type) = member.Parameters[i];
                    if (DeclarationOf(name) is not { } at) continue;
                    var isSelf = i == 0 && member.HasSelf;
                    if (isSelf && properties.Count > 0 && member.Written.Position.IsKnown)
                    {
                        selves[at] = properties;
                        var start = index.Offset(member.Written.Position);
                        chains.Add((new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1), name.Name, at));
                    }
                    var (meant, position) = type is not null ? Read(type, quiet)
                        : isSelf ? (self, default) : (TypeExpr.Any, default);
                    if (!meant.Equals(TypeExpr.Any))
                        declaredAt[at] = new DeclaredParameter(name.Name, meant, Unify.Show(meant), position);
                }
            }
        }

        (TypeExpr Type, SourcePosition At) Read(SExprBase written, Func<Symbol, TypeExpr> named)
        {
            try
            {
                return (TypeSyntax.Read(written, named), written.Position);
            }
            catch (EvalException)
            {
                return (TypeExpr.Any, default);
            }
        }

        int? SelfBefore(Symbol owner)
        {
            var offset = index.Offset(owner.Position);
            foreach (var (member, name, at) in chains)
                if (name == owner.Name && member.Start < offset && offset < member.End)
                    return at;
            return null;
        }

        Inferred? Property(Symbol target, string name) =>
            target.Position.IsKnown && (DeclarationOf(target) ?? SelfBefore(target)) is { } at && selves.TryGetValue(at, out var properties) && properties.TryGetValue(name, out var type)
                && !type.Equals(TypeExpr.Any)
                ? new(type, $"{name} is declared {type}")
                : null;

        var cells = new Dictionary<int, (Symbol Name, SExprBase Start)>();

        // What each name is bound to, for its type to be worked out from where it is asked.
        foreach (var (form, headIsLocal, _, _) in judged)
        {
            if (form.First is not Symbol head) continue;
            var language = !headIsLocal && typeSource.IsLanguage(head);
            BindRest(form, head);
            if (head.Name == "let" && form.Count > 1 && BindingList.Items(form[1]) is { } bindings)
                for (var i = 0; i + 1 < bindings.Count; i += 2)
                    BindEach(bindings[i], bindings[i + 1]);
            else if (language && head.Name == "loop" && form.Count > 2 && BindingList.Items(form[1]) is { } looped)
                BindLoop(form, [.. looped]);
            else if (form.Count == 3 && Evaluator.Unprefixed(head.Name) is var definer && DefinitionHeads.IsDefine(definer)
                     && !DefinitionHeads.IsAsync(definer))
                BindEach(form[1] is List annotated && TypeSyntax.IsAnnotated(annotated)
                    ? TypeSyntax.Split(annotated).Parameter
                    : form[1], form[2]);
            else if (!headIsLocal && inference.BindShaped(form, BindPattern, BindValue)) continue;
            else if (language && head.Name == "match" && form.Count > 3)
            {
                var matched = form[1];
                var clauses = Inference.MatchClauses(form);
                for (var i = 0; i < clauses.Count; i++)
                {
                    var earlier = i;
                    BindPattern(clauses[i].Pattern, () => inference.LeftFor(inference.TypeOf(matched), clauses.Take(earlier)));
                }
            }
            else if (!headIsLocal)
                for (var argument = 0; argument < form.Count - 1; argument++)
                {
                    if (form[argument + 1] is not List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda
                        || BindingList.Items(lambda[1]) is not { } parameters)
                        continue;
                    for (var parameter = 0; parameter < parameters.Count; parameter++)
                        if (parameters[parameter] is Symbol bound && DeclarationOf(bound) is { } at)
                        {
                            var (call, which, place) = (form, argument, parameter);
                            inference.Bind(at, () => inference.ParameterOf(call, which, place));
                        }
                }
        }

        BindCells();

        // Only once every name is bound, and before any type is asked for.
        foreach (var (form, headIsLocal, _, _) in judged)
            if (!headIsLocal)
            {
                inference.Narrow(form);
                inference.NarrowShaped(form);
            }

        void BindEach(SExprBase name, SExprBase value)
        {
            if (Destructuring.IsPattern(name)) BindPattern(name, () => inference.TypeOf(value));
            else
            {
                BindValue(name, value);
                if (name is Symbol symbol) Cell(symbol, value);
            }
        }

        void BindLoop(List loop, IReadOnlyList<SExprBase> bindings)
        {
            var carried = new System.Collections.Generic.List<(int At, Symbol Name, SExprBase Start)?>();
            for (var i = 0; i + 1 < bindings.Count; i += 2)
                if (bindings[i] is Symbol symbol && DeclarationOf(symbol) is { } at)
                    carried.Add((at, symbol, bindings[i + 1]));
                else
                {
                    BindPattern(bindings[i], () => null);
                    carried.Add(null);
                }

            inference.BindLoop(loop, carried);
        }

        // The rest parameter of a function is a list of what its type says.
        void BindRest(List form, Symbol head)
        {
            var word = Evaluator.Unprefixed(head.Name);
            var parameters = DefinitionHeads.IsLambda(word) && form.Count > 1 ? BindingList.Items(form[1])
                : (DefinitionHeads.IsDefn(word) || word == "defmacro") && form.Count > DefnLayout.ParametersAt(form)
                    ? BindingList.Items(form[DefnLayout.ParametersAt(form)])
                    : null;
            if (parameters is null) return;
            var rest = Array.FindIndex(parameters.ToArray(), Evaluator.IsRestMarker);
            if (rest < 0 || rest + 1 >= parameters.Count) return;
            var (written, type) = parameters[rest + 1] is List annotated && TypeSyntax.IsAnnotated(annotated)
                ? TypeSyntax.Split(annotated)
                : (parameters[rest + 1], null);
            if (written is not Symbol name || DeclarationOf(name) is not { } at) return;
            // That it is a list is plain from the &, so no hint says so.
            obvious.Add(at);
            inference.Bind(at, () =>
            {
                var item = type is not null && typeSource.ReadType(type, []) is { } read ? read : TypeExpr.Any;
                return new(new NamedType("List", item), $"{name.Name} gathers the arguments after &");
            });
        }

        // An atom that the file only reads and writes by name holds what is written to it.
        void Cell(Symbol name, SExprBase value)
        {
            if (value is List { Count: >= 2, First: Symbol { Name: "atom" } atom } made && typeSource.IsLanguage(atom)
                && DeclarationOf(name) is { } at && (file.ModuleName is null || !file.Exports.Contains(name.Name)))
                cells[at] = (name, made[1]);
        }

        void BindCells()
        {
            if (cells.Count == 0) return;
            var uses = new Dictionary<int, int>();
            var writes = cells.Keys.ToDictionary(at => at, _ => new System.Collections.Generic.List<List>());
            foreach (var (form, headIsLocal, _, _) in judged)
                if (!headIsLocal && form is { Count: >= 2, First: Symbol { Name: "deref" or "reset!" or "swap!" or "compare-and-set!" } head }
                    && typeSource.IsLanguage(head) && form[1] is Symbol target && DeclarationOf(target) is { } at
                    && writes.TryGetValue(at, out var written))
                {
                    uses[at] = uses.GetValueOrDefault(at) + 1;
                    if (head.Name != "deref") written.Add(form);
                }

            foreach (var (at, (name, start)) in cells)
                if (resolver.Resolve(at) is { } resolution
                    && resolution.Occurrences.Count(o => !o.IsDeclaration) == uses.GetValueOrDefault(at))
                    inference.BindCell(at, name, start, writes[at]);
        }

        void BindValue(SExprBase name, SExprBase value)
        {
            if (name is not Symbol symbol || DeclarationOf(symbol) is not { } at) return;
            inference.BindValue(at, symbol, value);
            if (TypeSyntax.IsLiteral(value)) obvious.Add(at);
        }

        // Where a pattern's names hold what is not nil, its type is that of what is there.
        void BindPattern(SExprBase pattern, Func<Inferred?> given) => inference.BindPattern(pattern, given, (name, type) =>
        {
            if (DeclarationOf(name) is { } at) inference.Bind(at, type);
        });

        if (question is not null) return question(inference, lists);

        var thrown = ExpectedToThrow(file, text, syntax);
        // A verb that is a macro takes code, but one that is a function takes values like any other.
        var skipped = new Spans(Forms(text, syntax.Top, w => NotCalls.Contains(w) && !MemberForms.Contains(w))
            .Concat(FrameVerbs(file, text, syntax.Top, name => LibraryOnce(name) is not null)));

        // The types that a question about a type is written with are read only when it runs.
        foreach (var (form, headIsLocal, _, span) in judged)
            if (!headIsLocal && form is { Count: 3, First: Symbol { Name: "expect" or "matches?" or "explain" or "fits?" } asked }
                && !skipped.Holds(span) && !thrown.Holds(span) && typeSource.IsLanguage(asked))
            {
                var named = Named(file, lists, unknown: true);
                // A local may hold a type.
                TypeExpr UnlessLocal(Symbol symbol) =>
                    symbol.Position.IsKnown && byStart.TryGetValue(index.Offset(symbol.Position), out var use) && use.IsLocal
                        ? TypeExpr.Any
                        : named(symbol);
                Read(form[1], UnlessLocal);
                if (asked.Name == "fits?") Read(form[2], UnlessLocal);
            }

        foreach (var (form, headIsLocal, _, span) in judged)
            if (!headIsLocal && form is { Count: 3, First: Symbol { Name: "cast" or "as" } conversion, Rest.First: Symbol { Package: null, Position.IsKnown: true } type }
                && !skipped.Holds(span) && !thrown.Holds(span) && typeSource.IsLanguage(conversion)
                && NoSuchType(type.Name, span))
                Emit(DotNet.UnknownType(type.Name, type.Position).Diagnostic, type.Position, $"unknown type {type.Name}", "unknown-type");

        // A name with a dot may be of an assembly that is not loaded here.
        bool NoSuchType(string name, TextRange at) =>
            name.IndexOfAny(['.', '/']) < 0 && !DotNet.TryFindType(name, out _)
            && (TypeNames.TrySplitGeneric(name, out var definition, out var arguments)
                ? arguments.Any(a => NoSuchType(a, at)) || Unheard(definition, at)
                : Unheard(name, at));

        bool Unheard(string name, TextRange at) =>
            names.Complete && !names.Known.Contains(name) && TypeAliases.Open(name) is null
            // What a loaded file imports is not followed.
            && !file.Requires.Any(r => r.IsLoad)
            && !Evaluator.IsAliasWithoutRunning(name, Session)
            && Session?.TryLookup(name, out _) != true
            && !_workspace.Files.Any(f => f.Definitions.Any(d => d.Name == name))
            && !IsTypeVariable(name, at);

        // A class or a method may have type variables of its own, which .NET knows when it runs.
        bool IsTypeVariable(string name, TextRange at)
        {
            bool Declares(SExprBase code) => code is List { IsEmpty: false } list
                && (list.First is not Symbol { Name: "cast" or "as" }
                    && list.Take(2).OfType<Symbol>().Any(s => GenericName.Split(s.Name).Variables.Contains(name))
                    || list.Any(Declares));

            return Forms(text, syntax.Top, MemberForms.Contains)
                .Any(m => m.Start <= at.Start && at.End <= m.End && lists.At(m.Start) is { } form && Declares(form));
        }

        foreach (var (written, _, _, _) in resolver.Calls)
        {
            if (!written.Position.IsKnown) continue;
            var start = index.Offset(written.Position);
            var span = new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
            if (opaque.Holds(span) || skipped.Holds(span) || headers.Contains(start) || metadata.Holds(span)
                || lists.At(start) is not { IsEmpty: false, First: Symbol head } form
                || !ReadsAValue.Contains(head.Name)
                || file.Definitions.Any(d => d.Name == head.Name))
                continue;

            if (head.Name == "def" && form.Count == 3 && IsNothing(form[2])) Report(Evaluator.NoResult(form[2]));
            if (head.Name == "let" && form.Count > 1)
            {
                var bindings = BindingList.Items(form[1]) ?? [];
                for (var i = 1; i < bindings.Count; i += 2)
                    if (IsNothing(bindings[i])) Report(Evaluator.NoResult(bindings[i]));
            }

            foreach (var test in ConditionsOf(head.Name, form))
                if (IsNothing(test)) Report(Evaluator.NoResult(test));
                else if (TypeSyntax.IsLiteral(test) && test is not BooleanValue)
                    Report(Evaluator.NotCondition(test, test, form));
                else if (test is Symbol or List { IsEmpty: false, First: KeywordValue } && KnownAs(test) is { } tested
                         && Unify.Never(tested.Type, new NamedType("Boolean")))
                    Report(Evaluator.NotConditionType(test, form, tested));
        }

        // What a call gives, as far as its arguments pick it.
        static DeclaredParameter? ResultOf(ClosureValue function, List call) =>
            function.Returns is { Type.Match: { } match } all && match.ResultOf(function, all.Type, call) is { } chosen
                ? all with { Type = chosen }
                : function.Returns;

        bool IsNothing(SExprBase code) => Evaluator.GivesNothing(code)
            && file.Definitions.All(d => d.Name != ((Symbol)((List)code).First).Name);

        foreach (var (call, use) in CallSites(file, text, syntax, byStart, resolver, opaque))
        {
            // An accessor such as (remove [this handler] ...) is no call of the function by its name.
            if (use.IsLocal || reassigned.Contains(use.Name) || headers.Contains(call.Start)
                || lists.At(call.Start) is not { } written)
                continue;
            JudgeCall(use.Name, written, new TextRange(call.Start, call.End));
        }

        foreach (var (form, headIsLocal, isStep, span) in judged)
            if (!headIsLocal && !isStep && !skipped.Holds(span) && form is { Count: > 2, First: Symbol { Name: "->" or "->>" } thread }
                && typeSource.IsLanguage(thread))
                JudgeSteps(form, last: thread.Name == "->>");

        void JudgeSteps(List form, bool last)
        {
            foreach (var (head, call, _) in Steps(form, last))
            {
                if (head is not Symbol { Position.IsKnown: true } function) continue;
                var start = index.Offset(function.Position);
                if (byStart.TryGetValue(start, out var use) && !use.IsLocal && !reassigned.Contains(use.Name))
                    JudgeCall(use.Name, call, new TextRange(start, start + function.Name.Length));
            }
        }

        void JudgeCall(string name, List written, TextRange span)
        {
            if (thrown.Holds(span)) return;
            if (!callees.TryGetValue(name, out var callee)) callees[name] = callee = Callee(name);
            if (name == "with" && callee is null && file.Definitions.All(d => d.Name != "with")) CheckCopy(written);
            if (callee is null && RecordCalled(name) is { } record && written.Count - 1 == record.Fields.Count)
            {
                foreach (var (field, argument) in record.Fields.Zip(written.Rest))
                    if (Evaluator.Unfit(name, new DeclaredParameter(field.Name, field.Type, field.Type.ToString(), field.At),
                            argument, written, KnownAs, typeSource.IsLanguage) is { } wrong)
                        Report(wrong);
            }
            else if (callee is var (closure, macro))
            {
                // A macro is given a name as it is written, not what it stands for.
                foreach (var wrong in Evaluator.UnfitArguments(closure, written, macro ? _ => null : KnownAs,
                         typeSource.IsLanguage))
                    Report(wrong);
                if (!macro) JudgeArities(closure, written);
                if (closure.Rules is { } rules && Evaluator.BrokenRule(
                        CallSignature.Of(closure.Name ?? name, closure.Written()) with { Rules = rules }, written) is { } broken)
                    Emit(broken.Diagnostic, broken.Position, broken.Detail, "argument-rule");
            }
            else if (!skipped.Holds(span))
            {
                var library = Made(name) ?? LibraryOnce(name);
                if (library is null) return;
                foreach (var wrong in Evaluator.UnfitArguments(library, written, KnownAs, typeSource.IsLanguage))
                    Report(wrong);
                if (library.Rules.Count > 0 && Evaluator.BrokenRule(library, written) is { } broken)
                    Emit(broken.Diagnostic, broken.Position, broken.Detail, "argument-rule");
            }
        }

        // A function given where one that is called with another number of arguments is declared.
        void JudgeArities(ClosureValue closure, List call)
        {
            if (closure.Types is not { } types) return;
            foreach (var (place, argument) in Evaluator.Placed(closure, call))
                if (types.Each[place] is { } declared
                    && Mismatch.Held(declared.Type) is FunctionType { Rest: null, Keys: null } asked
                    && ParametersOf(argument) is { } parameters
                    && Evaluator.UnfitArity(Evaluator.CalledName(closure, call), declared, asked, argument, parameters) is { } wrong)
                    Report(wrong);
        }

        // The parameters of a function that is written where it is given, or is the program's.
        IEnumerable<SExprBase>? ParametersOf(SExprBase given)
        {
            if (given is List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda)
                return BindingList.Items(lambda[1]);
            if (given is not Symbol { Position.IsKnown: true } name
                || !byStart.TryGetValue(index.Offset(name.Position), out var use) || use.IsLocal || reassigned.Contains(use.Name)
                || file.Definitions.Where(d => d.Name == use.Name && d.SymbolKind != 6).Take(2).ToList() is not [{ Broken: false } definition]
                || lists.At(definition.Start) is not { Count: > 2, First: Symbol head } form)
                return null;
            var word = Evaluator.Unprefixed(head.Name);
            if (DefinitionHeads.IsDefn(word))
                return form.Count > DefnLayout.ParametersAt(form)
                    ? TextDefinition.Parameters(form, word) is List made ? made : null
                    : null;
            // Not (define (name a) (fn ...)), which gives a function rather than being it.
            return DefinitionHeads.IsDefine(word) && (form[1] is Symbol || form[1] is List named && TypeSyntax.IsAnnotated(named))
                   && form[2] is List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } bound
                ? BindingList.Items(bound[1])
                : null;
        }

        foreach (var (form, headIsLocal, _, span) in judged)
            if (!headIsLocal && !skipped.Holds(span) && !thrown.Holds(span)
                && form is { Count: 3, First: Symbol { Name: "set!" } setter } && typeSource.IsLanguage(setter)
                && form[1] is Symbol { Position.IsKnown: true } target
                && resolver.Resolve(index.Offset(target.Position)) is { Declaration: { } declaration } resolution
                && resolution.Occurrences.Count(o => o.IsDeclaration) == 1
                && declaredAt.GetValueOrDefault(declaration.Range.Start) is { } assigned
                && Evaluator.Unfit("set!", assigned, form[2], form, KnownAs, typeSource.IsLanguage) is { } refused)
                Report(refused);

        foreach (var (closure, last) in genericResults)
        {
            if (!last.Position.IsKnown || thrown.Holds(new TextRange(index.Offset(last.Position), index.Offset(last.Position))))
                continue;
            var literal = TypeSyntax.IsLiteral(last) || last is VectorValue or MapValue or SetValue;
            var given = last is Symbol && !literal ? DeclaredAs(last)?.Type : null;
            if (!literal && (given is null || given.Equals(TypeExpr.Any) || given.Equals(closure.Returns!.Type)
                             || given is not TypeVariable && Unify.HasVariables(given)))
                continue;
            Report(Evaluator.NotOfVariable(closure.Name ?? "the function", closure.Returns!, last, given));
        }

        foreach (var (name, form) in definitions)
            if (form[2].Position.IsKnown && !thrown.Holds(new TextRange(index.Offset(form[2].Position), index.Offset(form[2].Position)))
                // A name that is defined twice may be declared another type each time.
                && declaredAt.GetValueOrDefault(index.Offset(name.Position)) is { } defined
                && Evaluator.Unfit("def", defined, form[2], form, KnownAs, typeSource.IsLanguage) is { } wrong)
                Report(wrong);

        foreach (var (closure, form, last) in writtenResults)
            if (last.Position.IsKnown && !thrown.Holds(new TextRange(index.Offset(last.Position), index.Offset(last.Position)))
                && Evaluator.Unfit(closure.Name ?? "the function", closure.Returns!, last, form, KnownAs, typeSource.IsLanguage) is { } wrong)
                Report(wrong);

        // In a match on a declared (Expr T), each case that says what it makes says what T is in its branch.
        if (strict)
            foreach (var (closure, form, last) in variableResults)
                foreach (var (code, said) in BranchResults(closure, last))
                    if (code.Position.IsKnown && !thrown.Holds(new TextRange(index.Offset(code.Position), index.Offset(code.Position)))
                        && Evaluator.Unfit(closure.Name ?? "the function",
                            new DeclaredParameter("the result", said, Unify.Show(said), closure.Returns!.At), code, form,
                            KnownAs, typeSource.IsLanguage) is { } wrong)
                        Report(wrong);

        IEnumerable<(SExprBase Result, TypeExpr Said)> BranchResults(ClosureValue closure, List written)
        {
            if (closure.Returns?.Type is not TypeVariable returned
                || written is not { Count: > 3, First: Symbol { Name: "match" }, Rest.First: Symbol matched })
                yield break;
            var at = closure.Parameters.IndexOf(matched.Name);
            if (at < 0 || closure.Types?.Each[at]?.Type.Declared is not { Definition: var sum } use || !SumTypes.IsIndexed(sum))
                yield break;
            var place = use.Arguments.ToList().FindIndex(a => a is TypeVariable v && v.Name == returned.Name);
            if (place < 0) yield break;

            foreach (var clause in Inference.MatchClauses(written))
                if (clause.Pattern is List { IsEmpty: false, First: Symbol head }
                    && sum.Case(head.Name[(head.Name.LastIndexOf('/') + 1)..])?.As?.Declared is { } instance
                    && place < instance.Arguments.Count && !Unify.HasVariables(instance.Arguments[place]))
                    yield return (clause.Result, instance.Arguments[place]);
        }

        foreach (var member in bodies)
        {
            if (member.Returns is not { } written || member.Body is not [.., var last] || !last.Position.IsKnown
                || !member.Written.Position.IsKnown)
                continue;
            var (meant, at) = Read(written, Named(file, lists, quiet: true));
            if (meant.Equals(TypeExpr.Any)
                || thrown.Holds(new TextRange(index.Offset(member.Written.Position), index.Offset(member.Written.Position)))
                || KnownAs(last) is { } given && !ConvertsNot(given.Type, meant))
                continue;
            if (Evaluator.Unfit(member.Name, new DeclaredParameter(Evaluator.TheResult, meant, Unify.Show(meant), member.ReturnsElsewhere ? default : at), last, member.Written,
                    KnownAs, typeSource.IsLanguage) is { } wrong)
                Report(wrong);
        }

        // .NET takes nil for a reference and widens a number, so neither is said to be wrong.
        static bool ConvertsNot(TypeExpr given, TypeExpr wanted) =>
            !given.Equals(TypeExpr.Nil) && Unify.Never(given, wanted) && !(IsNumber(given) && IsNumber(wanted));

        static bool IsNumber(TypeExpr type) => !Unify.Never(type, new NamedType("Number"));

        // What the shape of a macro says each expression of a call gives. The conditions of the language's own forms are
        // told as conditions, above.
        foreach (var (form, headIsLocal, _, span) in judged)
        {
            if (headIsLocal || skipped.Holds(span) || thrown.Holds(span) || form.First is not Symbol head) continue;
            var tests = typeSource.IsLanguage(head) && ReadsAValue.Contains(head.Name);
            foreach (var (code, part, type) in inference.Expected(form))
                if (!(tests && type is NamedType { Name: "Boolean" }) && Evaluator.Unfit(head.Name, new DeclaredParameter(part, type, Unify.Show(type), default), code, form,
                        KnownAs, typeSource.IsLanguage) is { } wrong)
                    Report(wrong);
        }

        // Computed types and intersections wherever one is written. Most texts have neither, which spares reading each
        // type again.
        var computes = ComputedTypes.Operators.Append(MatchType.Word).Any(word => text.Contains(word, StringComparison.Ordinal));
        var intersects = text.Contains("(and", StringComparison.Ordinal);
        foreach (var node in computes || intersects ? TypePlace.Written(text, syntax.Top) : [])
        {
            if (opaque.Holds(new TextRange(node.Start, node.End)) || thrown.Holds(new TextRange(node.Start, node.End))
                || !computes && !text.AsSpan(node.Start, node.End - node.Start).Contains("(and", StringComparison.Ordinal)
                || HalfWritten.Forms(text, node.Start, node.End) is not [var code])
                continue;
            var computed = ComputedTypes.IsIn(code);
            if (computed || intersects) Judge(code, computed);
        }

        // The types that are written elsewhere than after :type and :returns, of which only an intersection that nothing
        // can be is said here, as it fails wherever it is read.
        foreach (var (form, headIsLocal, _, span) in intersects ? judged : [])
        {
            if (headIsLocal || skipped.Holds(span) || thrown.Holds(span) || form.First is not Symbol head) continue;
            var written = head.Name switch
            {
                "expect" or "matches?" or "explain" when form.Count == 3 => [form[1]],
                "fits?" when form.Count == 3 => [form[1], form[2]],
                "defunion" => form.Skip(2).OfType<List>().SelectMany(c => c.Skip(1)).OfType<List>()
                    .Where(TypeSyntax.IsAnnotated).Select(field => TypeSyntax.Split(field).Type),
                _ => Enumerable.Empty<SExprBase>()
            };
            if (!typeSource.IsLanguage(head)) continue;
            foreach (var type in written) Judge(type, computed: false);
        }

        // A verb of frames reads keywords as columns, so nothing else checks what is written in it.
        foreach (var (form, headIsLocal, isStep, _) in judged)
            if (!headIsLocal && !isStep && form.First is Symbol verb && typeSource.FrameVerb(verb) is not null)
                inference.TypeOf(form);

        foreach (var (form, headIsLocal, isStep, span) in judged)
            if (!headIsLocal && !isStep && !skipped.Holds(span) && !thrown.Holds(span)
                && typeSource.DotNetCall(form) is var (member, taken))
                foreach (var wrong in Evaluator.UnfitArguments(member, taken, KnownAs, typeSource.IsLanguage))
                    Report(wrong);

        // What is wrong between the types that go through a call is found as its own type is worked out.
        foreach (var (form, headIsLocal, isStep, span) in judged)
            if (!headIsLocal && !isStep && !skipped.Holds(span) && !thrown.Holds(span)
                // (:base ...) calls the base class's constructor, and reads no key.
                && !baseCalls.Contains(form))
                inference.TypeOf(form);

        // A clause that is not at the start says nothing, so it is said wherever it is.
        foreach (var (form, headIsLocal, _, span) in judged)
            if (!headIsLocal && form.First is Symbol head && Evaluator.Unprefixed(head.Name) == "language"
                && typeSource.IsLanguage(head)
                && LanguageClause.Misplaced(form, text, span.Start) is { } wrong)
                Emit(wrong.Diagnostic, wrong.Position, wrong.Detail, "bad-form");

        if (strict)
            StrictRules(new StrictFile(file, text, index, lists, resolver, inference, typeSource, KnownAs, DeclarationOf,
                [.. judged.Where(j => !j.HeadIsLocal && !skipped.Holds(j.Span)).Select(j => (j.Form, j.IsStep))]),
                findings, seen);

        foreach (var (form, headIsLocal, isStep, span) in judged)
            if (!headIsLocal && !isStep && !skipped.Holds(span) && !thrown.Holds(span)
                && form.First is Symbol { Name: "match" } match && typeSource.IsLanguage(match))
                MatchRules(new MatchForm(text, index, form, Records(), KnownAs(form[1])?.Type,
                    ParameterDeclared(form[1]),
                    protocol => Extended(file, lists, protocol), strict), findings, seen);

        foreach (var (declaration, type) in inference.Bound())
            if (!obvious.Contains(declaration) && !type.Equals(TypeExpr.Any)) worked[declaration] = type;

        return null;

        // The fields that with is given and their values, where the record that is copied is certain.
        void CheckCopy(List call)
        {
            // A function of the file that has a record's name is what is called, not the record.
            if (call.Count < 3
                || call[1] is List { IsEmpty: false, First: Symbol made }
                    && file.Definitions.Any(d => d.Name == made.Name && d.Form is not ("defrecord" or "defunion"))
                || KnownAs(call[1])?.Type is not RecordStaticType record)
                return;
            var fields = record.Fields.Select(f => f.Name).ToList();
            for (var i = 2; i < call.Count; i += 2)
            {
                if (call[i] is not KeywordValue { Position.IsKnown: true } key) continue;
                if (fields.IndexOf(key.Name) is >= 0 and var at)
                {
                    var field = record.Fields[at];
                    if (i + 1 < call.Count && Evaluator.Unfit(record.Name,
                            new DeclaredParameter(field.Name, field.Type, field.Type.ToString(), field.At),
                            call[i + 1], call, KnownAs, typeSource.IsLanguage) is { } wrong)
                        Report(wrong);
                    continue;
                }

                var diagnostic = Evaluator.UnknownFieldDiagnostic(record.Name, fields, key);
                Emit(diagnostic, key.Position, diagnostic.Primary!.Text!, "unknown-field");
            }
        }

        // Null too where the name is defined more than once.
        RecordStaticType? RecordCalled(string name)
        {
            if (called.TryGetValue(name, out var known)) return known;
            var origin = _crossFile.OriginOf(file, name);
            var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, name);
            var once = !defining.IsBuiltIn
                && defining.Definitions.Where(d => d.Name == own && d.SymbolKind != 6).Take(2).ToList()
                    is [{ Form: "defrecord" or "defunion" }];
            var types = !once ? null
                : defining.Uri == file.Uri ? Records()
                : TypesIn(defining, new SourceLists(defining.Text));
            return called[name] = types?.GetValueOrDefault(own) as RecordStaticType;
        }

        CallSignature? LibraryOnce(string name) =>
            libraries.TryGetValue(name, out var known) ? known : libraries[name] = Library(name);

        // The signature of the library's function that a name calls, where the file has no other by it.
        CallSignature? Library(string name) =>
            _crossFile.OriginOf(file, name) is { } origin ? Shipped(origin, name)
            : file.Definitions.All(d => d.Name != name)
              && (Session is null || Evaluator.ValueWithoutRunning(name, Session) == Evaluator.ValueWithoutRunning(name))
              && Evaluator.LibrarySignature(name) is { } signature && !Members().Contains(name)
                ? signature
                : null;

        // The same of a function of a module that ships with Lispish, such as f/column.
        CallSignature? Shipped(Origin origin, string name)
        {
            if (!origin.File.IsBuiltIn) return null;
            var definition = origin.File.Definitions.FirstOrDefault(d => d.Name == origin.Name && d.SymbolKind == Definitions.Function);
            if (definition is null || SignatureOfDefinition(origin.File.Text, definition) is not { } written) return null;
            var typed = RequiredLibraries.Typed(origin.File.ModuleName!, definition, written) with { Name = name };
            return typed.Parameters.Any(p => p.Type is not null) || typed.Result is not null ? typed : null;
        }

        // The signature of the function that a macro makes by a name, where its shape says what that is.
        CallSignature? Made(string name)
        {
            if (made.TryGetValue(name, out var known)) return known;
            made[name] = null;
            var definitions = file.Definitions.Where(d => d.Name == name && d.SymbolKind != 6).Take(2).ToList();
            return made[name] = definitions is [{ Broken: false } definition] && lists.At(definition.Start) is { } form
                ? inference.DefinedBy(form, name)
                : null;
        }

        // What a protocol or an interface names its functions is in no list of definitions.
        HashSet<string> Members()
        {
            if (members is not null) return members;
            members = new HashSet<string>(StringComparer.Ordinal);
            TypesOf(file, lists, members, constraints);
            return members;
        }

        // What a name calls, where there is one thing that it can be.
        (ClosureValue Closure, bool Macro)? Callee(string name)
        {
            var origin = _crossFile.OriginOf(file, name);
            // What ships with Lispish has its types in the tables, which its source only adds to for options.
            if (origin?.File.IsBuiltIn == true) return null;
            var (defining, own) = origin is { } found ? (found.File, found.Name) : (file, name);
            var definitions = defining.Definitions.Where(d => d.Name == own && d.SymbolKind != 6).Take(2).ToList();
            if (definitions is [var definition])
            {
                if (definition.Broken) return null;
                var here = defining.Uri == file.Uri;
                var source = here ? lists : new SourceLists(defining.Text);
                var at = here ? index : new TextIndex(defining.Text);
                if (FormAt(source, definition.Start) is not { } form
                    || Function(defining, source, form, unknown: false) is not var (closure, _))
                    return null;
                return (here ? closure : Elsewhere(closure), definition.Form == "defmacro");
            }

            if (definitions.Count > 0 || !names.Complete && Session is null) return null;
            return Evaluator.ValueWithoutRunning(name, Session) switch
            {
                // What the language's own declares of itself is for running and strict mode: a call is judged by LibraryTypes.
                ClosureValue closure when Evaluator.LibraryNameOf(name, closure) is null
                    && (closure.Types is not null || closure.Returns is not null || closure.Rules is not null)
                    => (Elsewhere(closure), false),
                _ => null
            };
        }

        static List? FormAt(SourceLists source, int offset)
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
        static ClosureValue Elsewhere(ClosureValue closure) => closure with
        {
            Types = closure.Types is not { } types
                ? null
                : types with { Each = [.. types.Each.Select(d => d is null ? null : d with { At = default })] },
            Rules = closure.Rules is not { } rules ? null : [.. rules.Select(r => r with { At = default })],
            Returns = closure.Returns is { } returns ? returns with { At = default } : null
        };

        // The function that a form makes, where it declares types, with its parameters as written.
        (ClosureValue Closure, List Parameters)? Function(FileInfo from, SourceLists source, List form, bool unknown)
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
                    function.FirstOrDefault(DeclaredRules.IsDeclaration), ResultIn(word, form), typeVariables, constraint) is { } read
                    && (read.Types is not null || read.Rules is not null || read.Returns is not null || typeVariables.Count > 0)
                ? (read with
                {
                    IsAsync = DefinitionHeads.IsAsync(word)
                        || function.First is Symbol lambdaHead && DefinitionHeads.IsAsync(Evaluator.Unprefixed(lambdaHead.Name))
                }, list)
                : null;
        }

        // What names mean as types in a file. Those of no type are reported where asked, if every name can be told.
        Func<Symbol, TypeExpr> Named(FileInfo from, SourceLists source, bool unknown = false, bool quiet = false)
        {
            return written =>
            {
                if (!quiet && from.Uri == file.Uri && written.Position.IsKnown
                    && TypeSyntax.Canonical(written.Name) is var spelled && spelled != written.Name)
                    Spelled(written, spelled);
                var types = TypesIn(from, source);
                if (types.GetValueOrDefault(written.Name) is { } own) return own;
                if (Evaluator.TypeWithoutRunning(written, Session) is { } known) return known;
                var name = written.Name;
                // A full name may be of an assembly that is not loaded here.
                if (unknown && written.Position.IsKnown
                    && (name.StartsWith("lispish/", StringComparison.Ordinal)
                        || name.IndexOfAny(['.', '/']) < 0 && names.Complete && !names.Known.Contains(name)
                        && !_workspace.Files.Any(f => f.Definitions.Any(d => d.Name == name))))
                    Emit(Evaluator.UnknownTypeDiagnostic(written), written.Position, $"unknown type {name}", "unknown-type");

                return TypeExpr.Any;
            };
        }
    }

    // The calls that a threading form's steps make, each with what the steps before it give, or null for the first.
    private static IEnumerable<(SExprBase Head, List Call, SExprBase? Threaded)> Steps(List form, bool last)
    {
        var parts = form.ToArray();
        var value = parts[1];
        foreach (var step in parts.Skip(2))
        {
            var items = step is List { IsEmpty: false } written ? written.ToArray() : [step];
            SExprBase[] made = last ? [.. items, value] : [items[0], value, .. items[1..]];
            var call = BindingList.Build(made, step.Position);
            yield return (items[0], call, value == parts[1] ? null : value);
            value = call;
        }
    }

    // The forms that bind or test a value.
    private static readonly HashSet<string> ReadsAValue =
        new(StringComparer.Ordinal) { "def", "let", "if", "when", "unless", "while", "not", "and", "or", "cond", "for", "doseq" };

    // The expressions that a form tests.
    private static IEnumerable<SExprBase> ConditionsOf(string head, List form)
    {
        var parts = form.ToArray();
        return head switch
        {
            "if" or "when" or "unless" or "while" or "not" => parts.Skip(1).Take(1),
            "and" or "or" => parts.Skip(1),
            "cond" => parts.Where((part, i) => i % 2 == 1 && part is not KeywordValue { Name: "else" }),
            "for" or "doseq" when parts.Length > 1 && BindingList.Items(parts[1]) is { } bindings =>
                bindings.Where((_, i) => i > 0 && bindings[i - 1] is KeywordValue { Name: "when" or "while" }),
            _ => []
        };
    }

    // The T of the ":returns T" that a definition's body starts with, perhaps after its doc.
    private static SExprBase? ResultIn(string word, List form)
    {
        var body = word == "defmacro" ? 3 : DefinitionHeads.IsDefn(word) ? DefnLayout.ParametersAt(form) + 1 : 2;
        // (def name (fn [a] :returns T a))
        if (DefinitionHeads.IsDefine(word) && form is { Count: 3 } && form[2] is List made && form[1] is Symbol)
            (form, body) = (made, 2);
        if (form.Count > body + 1 && form[body] is StringValue) body++;
        return DefnLayout.AfterReturns(form, body) > body ? form[body + 1] : null;
    }

    // What inference is told by the check that asks it, which is set up once the file has been read.
    private sealed class TypeSource : ITypeSource
    {
        public Func<Symbol, Inferred?> Declared { get; set; } = static _ => null;

        public Func<Symbol, int?> BindingOf { get; set; } = static _ => null;

        public Func<Symbol, bool> IsMacro { get; set; } = static _ => false;

        public Func<List, Inferred?> StaticResult { get; set; } = static _ => null;

        public Func<Symbol, Callable?> CalleeOf { get; set; } = static _ => null;
        public Func<List, (CallSignature, List)?> DotNetCall { get; set; } = static _ => null;

        public Func<Symbol, bool> IsLanguage { get; set; } = static _ => false;

        public Func<Symbol, Inferred?> ResultOf { get; set; } = static _ => null;

        public Func<Symbol, string, Inferred?> Property { get; set; } = static (_, _) => null;

        public Func<SExprBase, IReadOnlyList<string>, TypeExpr?> ReadType { get; set; } = static (_, _) => null;

        public Func<Symbol, Evaluator.SpecialForm?> ShapeOf { get; set; } = static _ => null;

        public Func<Symbol, string?> FrameVerb { get; set; } = static _ => null;

        public Action<string, SourcePosition, string, string, string, IReadOnlyList<string>, Inferred> UnknownColumn
        {
            get;
            set;
        } = static (_, _, _, _, _, _, _) => { };

        public Action<string, SourcePosition, string, Inferred, string> Report { get; set; } = static (_, _, _, _, _) => { };

        public Action<string, SourcePosition, string, Inferred, string> ReportStrict { get; set; } = static (_, _, _, _, _) => { };

        Inferred? ITypeSource.Declared(Symbol name) => Declared(name);

        int? ITypeSource.BindingOf(Symbol name) => BindingOf(name);

        bool ITypeSource.IsMacro(Symbol head) => IsMacro(head);

        Inferred? ITypeSource.StaticResult(List call) => StaticResult(call);

        Callable? ITypeSource.CalleeOf(Symbol head) => CalleeOf(head);
        (CallSignature, List)? ITypeSource.DotNetCall(List call) => DotNetCall(call);

        bool ITypeSource.IsLanguage(Symbol head) => IsLanguage(head);

        Inferred? ITypeSource.ResultOf(Symbol head) => ResultOf(head);

        Inferred? ITypeSource.Property(Symbol target, string name) => Property(target, name);

        TypeExpr? ITypeSource.ReadType(SExprBase type, IReadOnlyList<string> variables) => ReadType(type, variables);

        Evaluator.SpecialForm? ITypeSource.ShapeOf(Symbol head) => ShapeOf(head);

        string? ITypeSource.FrameVerb(Symbol head) => FrameVerb(head);

        void ITypeSource.UnknownColumn(string message, SourcePosition at, string label, string hint, string name,
            IReadOnlyList<string> near, Inferred origin) => UnknownColumn(message, at, label, hint, name, near, origin);

        void ITypeSource.Report(string message, SourcePosition at, string label, Inferred origin, string hint) =>
            Report(message, at, label, origin, hint);

        void ITypeSource.ReportStrict(string message, SourcePosition at, string label, Inferred origin, string hint) =>
            ReportStrict(message, at, label, origin, hint);
    }
}
