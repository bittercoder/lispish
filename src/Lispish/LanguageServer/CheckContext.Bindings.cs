namespace Lispish.LanguageServer;

// Binds and narrows the names of a file, for inference to work their types out from.
internal sealed partial class Server
{
    private sealed partial class CheckContext
    {
        // The calls that are judged, with the list that each was read as.
        public System.Collections.Generic.List<(List Form, bool HeadIsLocal, bool IsStep, TextRange Span)> Judged { get; } = [];
        // The members of types are written as calls are, and what their parameters take is declared.
        public HashSet<int> Headers { get; } = [];
        public Spans Metadata { get; } = new();
        public System.Collections.Generic.List<Member> Bodies { get; } = [];
        public HashSet<List> BaseCalls { get; } = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<int, (Symbol Name, SExprBase Start, bool IsAgent)> _cells = [];
        private readonly HashSet<int> _boundCells = [];
        // The locals of a let that set! writes to, by where each is declared.
        private readonly System.Collections.Generic.List<(int At, Symbol Name, SExprBase Start)> _setLocals = [];
        // Those of them that every write to is seen, so have a type.
        private readonly HashSet<int> _typedSetLocals = [];


        private static readonly HashSet<string> CellUses =
            new(StringComparer.Ordinal) { "deref", "reset!", "swap!", "compare-and-set!" };

        private void Bind(IReadOnlyList<SymbolResolver.Call> calls)
        {
            var found = CollectCalls(calls);
            DeclareAllMembers(found);
            Judged.AddRange(found);
            BindNames(found);
            BindCells();
            BindSetLocals();
            NarrowNames(found);
        }

        private System.Collections.Generic.List<(List Form, bool HeadIsLocal, bool IsStep, TextRange Span)> CollectCalls(
            IReadOnlyList<SymbolResolver.Call> calls)
        {
            var found = new System.Collections.Generic.List<(List Form, bool HeadIsLocal, bool IsStep, TextRange Span)>();
            foreach (var (written, headIsLocal, isStep, _) in calls)
            {
                if (!written.Position.IsKnown) continue;
                var start = _index.Offset(written.Position);
                var span = new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
                if (!opaque.Holds(span) && lists.At(start) is { IsEmpty: false } read) found.Add((read, headIsLocal, isStep, span));
            }

            return found;
        }

        private void DeclareAllMembers(System.Collections.Generic.List<(List Form, bool HeadIsLocal, bool IsStep, TextRange Span)> calls)
        {
            foreach (var (form, headIsLocal, _, _) in calls)
                if (!headIsLocal && form.First is Symbol { Name: var word } definer && MemberForms.Contains(word)
                    && _typeSource.IsLanguage(definer))
                    DeclareMembers(MembersOf(form), word);
            calls.RemoveAll(j => Headers.Contains(j.Span.Start) || Metadata.Holds(j.Span));
        }

        private void DeclareMembers(Members members, string word)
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
                    var start = _index.Offset(written.Position);
                    Metadata.Add(new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1));
                }

            BaseCalls.UnionWith(members.BaseCalls);
            if (word == "defclass" && form.Count > 1 && form[1] is Symbol made) DeclareClass(made.Name, members, quiet);
            var properties = members.Properties.ToDictionary(p => p.Key, p => Read(p.Value, quiet).Type);
            foreach (var member in members.All)
            {
                if (member.Written.Position.IsKnown) Headers.Add(_index.Offset(member.Written.Position));
                // A method of extend returns what the protocol says that its function does.
                if (word == "extend" && form is { Count: > 2 } && form[2] is Symbol protocol)
                {
                    var (returns, own) = server.ProtocolResult(file, lists, protocol.Name.Split('/')[^1], member.Name);
                    Bodies.Add(member with { Returns = returns, ReturnsElsewhere = !own });
                }
                else if (member is { Returns: null, Base: { } inherited }
                         // A setter gives nothing, whatever its property holds.
                         && (member.Property is null || member.Name == "get")
                         && server.InheritedResult(file, lists, inherited, member.Property ?? member.Name,
                             member.Property is null ? member.Parameters.Count - 1 : null,
                             written => Read(written, quiet).Type is NamedType full ? full.Name : written.ToSyntax())
                             is (var given, var own, var from))
                {
                    Bodies.Add(member with { Returns = given, ReturnsElsewhere = !own, Base = from, Clause = inherited });
                }
                else Bodies.Add(member);
                var signature = word == "extend" && form is { Count: > 2 } && form[2] is Symbol extends
                    ? server.ProtocolFunction(file, lists, extends.Name.Split('/')[^1], member.Name)?.Signature?.Types
                    : InheritedSignature(member, quiet);
                for (var i = 0; i < member.Parameters.Count; i++)
                {
                    var (name, type) = member.Parameters[i];
                    // A method of extend takes what the protocol says, and one that is inherited what its interface does.
                    var at_ = i - (word != "extend" && member.HasSelf ? 1 : 0);
                    var said = type ?? (signature is not null && at_ >= 0 && at_ < signature.Length ? signature[at_] : null);
                    if (said is { } written
                        && name.Position.IsKnown)
                        // .NET calls an inherited method, so may give it nil.
                        Assigned(_index.Offset(name.Position),
                            AssignedType(name.Name, written, quiet, ofDotNet: type is not null || word != "extend"));
                    if (DeclarationOf(name) is not { } at) continue;
                    // What gathers the arguments after & is a list, whatever its items are.
                    if (type is not null && !(i > 0 && Evaluator.IsRestMarker(member.Parameters[i - 1].Name)))
                        NoteWritten(name, type);
                    var isSelf = i == 0 && member.HasSelf;
                    if (isSelf && properties.Count > 0 && member.Written.Position.IsKnown)
                    {
                        _selves[at] = properties;
                        if (word == "defclass" && form[1] is Symbol own) _selfClasses[at] = own.Name;
                        var start = _index.Offset(member.Written.Position);
                        _chains.Add((new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1), name.Name, at));
                    }
                    var (meant, position) = said is not null ? Read(said, quiet)
                        : isSelf ? (self, default) : (TypeExpr.Any, default);
                    // An inherited type may be written in another file, where its place says nothing in this one.
                    if (type is null && word != "extend") position = default;
                    if (SaysSomething(meant))
                        _declaredAt[at] = new DeclaredParameter(name.Name, meant, Unify.Show(meant), position);
                }
            }
        }

        // What an :implements or :extends clause gives the parameters of a method, where one method takes as many. A
        // method that takes as many as none of them do is reported.
        private SExprBase?[]? InheritedSignature(Server.Member member, Func<Symbol, TypeExpr> named)
        {
            if ((member.Clause ?? member.Base) is not { } from || member.Property is not null) return null;
            var signatures = server.InheritedSignatures(file, lists, from, member.Name,
                written => Read(written, named).Type is NamedType full && DotNet.TryFindType(full.Name, out var type)
                    ? type : null);
            if (signatures is not { Count: > 0 }) return null;
            var count = member.Parameters.Count - (member.HasSelf ? 1 : 0);
            var fitting = signatures.Where(s => s.Length == count).ToList();
            // Every class is an object, whatever else it is, so may override what object has.
            if (fitting.Count == 0 && !typeof(object).GetMethods().Any(m => m.Name == member.Name && m.GetParameters().Length == count))
                ReportNoSuchParameters(member, from, signatures);
            return fitting is [var only] ? only : null;
        }

        private void ReportNoSuchParameters(Server.Member member, SExprBase from, IEnumerable<SExprBase?[]> signatures)
        {
            if (!member.Written.Position.IsKnown) return;
            var name = member.Written.OfType<Symbol>().FirstOrDefault(s => s.Name == member.Name);
            var at = name?.Position ?? member.Written.Position;
            var owner = from.ToSyntax();
            var counts = Suggest.Join([.. signatures.Select(s => s.Length).Distinct().Order().Select(c => c.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
            var label = $"{owner} has no {member.Name} with these parameters";
            var self = member.HasSelf ? " after the parameter for the object itself" : "";
            Emit(new Diagnostic("No inherited member takes these")
            {
                Primary = new Label(default, label),
                Hint = $"{member.Name} of {owner} takes {counts}{self}. Write as many."
            }, at, label, "wrong-arity", Warning);
        }

        private void Assigned(int at, (DeclaredParameter, bool)? held)
        {
            if (held is { } known) _assignedAt[at] = known;
        }

        private (DeclaredParameter Declared, bool TakesNil)? AssignedType(
            string name, SExprBase type, Func<Symbol, TypeExpr> named, bool ofDotNet)
        {
            var (meant, position) = Read(type, named);
            if (!SaysSomething(meant)) return null;
            // .NET takes nil for a reference. A C# name such as double is not one of Lispish's own.
            var value = meant switch
            {
                ValuesType { IsEnum: true } => true,
                DeclaredType { IsRecord: true } record => IsStruct(record.Name, record.Module),
                NamedType { Arguments.Count: 0 } plain =>
                    plain.Name == "Integer" || BuiltInType.Named(plain.Name)?.Carrier is { IsValueType: true }
                    || DotNet.TryFindType(plain.Name, out var found) && found.IsValueType,
                _ => false
            };
            return (new DeclaredParameter(name, meant, Unify.Show(meant), position), ofDotNet && !value);
        }

        // The names that let or def binds to new of a class, by where each is declared.
        private readonly Dictionary<int, Symbol> _madeAt = [];

        private void NoteMade(SExprBase target, SExprBase value)
        {
            if (target is Symbol name && Made(value) is { } made && DeclarationOf(name) is { } at) _madeAt[at] = made;
        }

        private Symbol? Made(SExprBase value) =>
            value is List { Count: >= 2, First: Symbol { Name: "new" } head } call && call[1] is Symbol made
            && TypeSource.IsLanguage(head)
                ? made
                : null;

        // The class that new is written to make, there or where the name is bound. A name bound more than once, or
        // written by set!, may hold something else.
        private Symbol? MadeIn(SExprBase value)
        {
            if (value is not Symbol { Position.IsKnown: true } name) return Made(value);
            return !IsAssigned(name) && ResolutionOf(name) is { Declaration: { } declaration } resolution
                   && resolution.Occurrences.Count(o => o.IsDeclaration) == 1
                ? _madeAt.GetValueOrDefault(declaration.Range.Start)
                : null;
        }

        // The class of the file's that the argument is made from, where it cannot be of the parameter's type. The checker
        // reads such a type as Any, so its written name is all that says which class it is.
        public string? NeverMade(DeclaredParameter declared, SExprBase argument)
        {
            var mode = ClassConstraints.ModeOf(declared.Type);
            if (MadeIn(argument) is not { } made || !_extends.ContainsKey(made.Name)) return null;
            var wanted = mode is null ? declared.Written : declared.Written.TrimStart('(').Split(' ')[0];
            if (!_extends.ContainsKey(wanted)) return null;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var derives = false;
            for (var at = _extends[made.Name]; at is not null && seen.Add(at); at = _extends.GetValueOrDefault(at))
            {
                derives |= at == wanted;
                // A base from another file may derive from the class wanted. One of .NET's cannot.
                if (!_extends.ContainsKey(at) && DotNet.FindTypeOrNull(at) is null) return null;
            }
            var never = mode switch
            {
                ClassConstraints.Exact => made.Name != wanted,
                ClassConstraints.Derived => !derives,
                _ => made.Name != wanted && !derives
            };
            return never ? made.Name : null;
        }

        // A union without cases of its own reads as Any, and still holds its values to the cases.
        private static bool SaysSomething(TypeExpr type) => !type.Equals(TypeExpr.Any) || type.Declared is not null;

        // The file's own record of the name, or else one of a file that it reaches.
        private bool IsStruct(string name, string module)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { file.Uri };
            var pending = new Queue<FileInfo>([file]);
            while (pending.TryDequeue(out var next))
            {
                if ((next.ModuleName ?? "") == module
                    && next.Named(name).Where(d => d.Form == "defrecord").ToList() is { Count: > 0 } records)
                {
                    var source = next == file ? lists : new SourceLists(next.Text);
                    // A distinct type is made as a struct record of one value.
                    return records.Any(d => source.At(d.Start) is { } record
                        && (DistinctTypes.Is(record) || Evaluator.IsWrittenStruct(record)));
                }

                foreach (var require in next.Requires)
                    if (server._workspace.Resolve(next, require) is { } required && seen.Add(required.Uri))
                        pending.Enqueue(required);
            }

            return false;
        }

        private void DeclareClass(string name, Members members, Func<Symbol, TypeExpr> named)
        {
            // A class that is defined twice may have another type for a property each time.
            if (_classes.ContainsKey(name))
            {
                _classes[name] = [];
                _extends.Remove(name);
                return;
            }

            var bases = members.Form.Skip(2).OfType<List>()
                .Where(m => m is { IsEmpty: false, First: KeywordValue { Name: "extends" } })
                .SelectMany(m => m.Rest.OfType<Symbol>());
            _extends[name] = bases.FirstOrDefault()?.Name;
            foreach (var extended in bases)
            foreach (var property in members.Properties.Keys)
                _redeclared.Add((extended.Name, property));

            var properties = _classes[name] = new(StringComparer.Ordinal);
            foreach (var (property, type) in members.Properties)
                if (AssignedType(property, type, named, ofDotNet: true) is { } assigned)
                    properties[property] = assigned;
        }

        // What set! holds a property of an object to, where the class of the object is certain.
        public (DeclaredParameter Declared, bool TakesNil)? AssignedProperty(Symbol owner, string property)
        {
            if (!owner.Position.IsKnown || (DeclarationOf(owner) ?? SelfBefore(owner)) is not { } at) return null;
            var made = _selfClasses.GetValueOrDefault(at)
                       ?? (IsAssigned(owner) ? null
                           : _instances.GetValueOrDefault(at) ?? ClassWritten(at, property)
                             ?? (KnownAs(owner)?.Type as NamedType)?.Name);
            return made is not null && (_classes.TryGetValue(made, out var properties) || TryReadRequired(made, out properties))
                   && properties.TryGetValue(property, out var held)
                ? held
                : null;
        }

        // The class of a required file, read the first time that one of its objects is written to. Where it is declared is
        // in the other file, so there is no place in this one to point at.
        private bool TryReadRequired(string name, out Dictionary<string, (DeclaredParameter, bool)> properties)
        {
            _classes[name] = properties = new(StringComparer.Ordinal);
            if (server.ClassIn(file, name) is not var (owner, source, members)) return false;

            var named = Named(owner, source, quiet: true);
            foreach (var (property, type) in members.Properties)
                if (AssignedType(property, type, named, ofDotNet: true) is var (declared, takesNil))
                    properties[property] = (declared with { At = default }, takesNil);
            return true;
        }

        // A parameter may be given a subclass, which can declare the property again with another type.
        private string? ClassWritten(int at, string property) =>
            _writtenAt.GetValueOrDefault(at) is { } name && !_redeclared.Contains((name, property)) ? name : null;

        public (TypeExpr Type, SourcePosition At) Read(SExprBase written, Func<Symbol, TypeExpr> named)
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

        private int? SelfBefore(Symbol owner)
        {
            var offset = _index.Offset(owner.Position);
            foreach (var (member, name, at) in _chains)
                if (name == owner.Name && member.Start < offset && offset < member.End)
                    return at;
            return null;
        }

        private Inferred? Property(Symbol target, string name) =>
            target.Position.IsKnown && (DeclarationOf(target) ?? SelfBefore(target)) is { } at && _selves.TryGetValue(at, out var properties) && properties.TryGetValue(name, out var type)
                && !type.Equals(TypeExpr.Any)
                ? new(type, $"{name} is declared {type}")
                : null;

        private void BindNames(System.Collections.Generic.List<(List Form, bool HeadIsLocal, bool IsStep, TextRange Span)> calls)
        {
            // What each name is bound to, for its type to be worked out from where it is asked.
            foreach (var (form, headIsLocal, isStep, _) in calls)
            {
                // A step is written without the value that it is given first.
                if (!isStep && form.First is List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } called)
                    BindCalled(called, form);
                if (form.First is not Symbol head) continue;
                var language = !headIsLocal && _typeSource.IsLanguage(head);
                BindParameters(form, head);
                if (head.Name == "let" && form.Count > 1 && BindingList.Items(form[1]) is { } bindings)
                    for (var i = 0; i + 1 < bindings.Count; i += 2)
                    {
                        BindEach(bindings[i], bindings[i + 1]);
                        NoteMade(bindings[i], bindings[i + 1]);
                        SetLocal(bindings[i], bindings[i + 1]);
                    }
                else if (language && head.Name == "loop" && form.Count > 2 && BindingList.Items(form[1]) is { } looped)
                    BindLoop(form, [.. looped]);
                else if (language && head.Name is "flow" or "pipeline" && form.Count > 1 && form[1] is Symbol flow)
                {
                    if (DeclarationOf(flow) is { } at)
                        Inference.Bind(at, () => new(new NamedType("Map"), $"{flow.Name} is a flow"));
                }
                else if (form.Count == 3 && Evaluator.Unprefixed(head.Name) is var definer && DefinitionHeads.IsDefine(definer)
                         && !DefinitionHeads.IsAsync(definer))
                {
                    var target = form[1] is List annotated && TypeSyntax.IsAnnotated(annotated)
                        ? TypeSyntax.Split(annotated).Parameter
                        : form[1];
                    BindEach(target, form[2]);
                    NoteMade(target, form[2]);
                }
                else if (language && head.Name is "flow" or "pipeline" && form.Count > 2 && form[1] is Symbol graph)
                    BindValue(graph, form);
                else if (language && head.Name == "match" && form.Count > 3)
                {
                    var matched = form[1];
                    var clauses = Inference.MatchClauses(form);
                    for (var i = 0; i < clauses.Count; i++)
                    {
                        var earlier = i;
                        BindPattern(clauses[i].Pattern, () => Inference.LeftFor(Inference.TypeOf(matched), clauses.Take(earlier)),
                            matching: true);
                    }
                }
                else if (!headIsLocal && Inference.BindShaped(form, (pattern, given) => BindPattern(pattern, given), BindValue)) continue;
                else if (language && head.Name == "receive")
                    // A message's type is not known, but a pattern that names a case says what its fields hold.
                    foreach (var clause in Inference.MatchClauses(form, 1))
                        BindPattern(clause.Pattern, () => null, matching: true);
                else if (language && IsThread(head.Name) && form.Count > 2)
                    BindThreaded(form);
                // A step is bound with the thread that it is in, which has the value that it is given first.
                else if (!headIsLocal && !isStep)
                    BindGiven(form);
            }
        }

        private bool _narrowedTop;

        private void NarrowNames(System.Collections.Generic.List<(List Form, bool HeadIsLocal, bool IsStep, TextRange Span)> calls)
        {
            // Only once every name is bound, and before any type is asked for.
            // Once, as marking a name can read a function that brings us back here.
            if (!_narrowedTop)
            {
                _narrowedTop = true;
                Inference.NarrowTopLevel(lists.Forms);
            }

            foreach (var (form, headIsLocal, _, _) in calls)
                if (!headIsLocal)
                {
                    Inference.Narrow(form);
                    Inference.NarrowShaped(form);
                }
        }

        // The parameters of each fn that is written as an argument of a call.
        private void BindGiven(List form)
        {
            for (var argument = 0; argument < form.Count - 1; argument++)
            {
                if (form[argument + 1] is not List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda
                    || BindingList.Items(lambda[1]) is not { } parameters)
                    continue;
                // What & gathers is a list, which BindParameters says.
                foreach (var (written, place) in Evaluator.ByPlace(parameters).Select((p, i) => (p, i)))
                    if (written is Symbol bound && DeclarationOf(bound) is { } at)
                    {
                        var (call, which) = (form, argument);
                        Inference.Bind(at, () => Inference.ParameterOf(call, which, place));
                    }
            }
        }

        private void BindThreaded(List form)
        {
            foreach (var (_, call, _) in Steps(form))
                if (call.First is List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } called)
                    BindCalled(called, call);
                else BindGiven(call);
        }

        // A function that is called where it is written takes the arguments of that call.
        private void BindCalled(List lambda, List call)
        {
            if (BindingList.Items(lambda[1]) is not { } parameters) return;
            var arguments = call.Rest.ToArray();
            for (var i = 0; i < parameters.Count && i < arguments.Length; i++)
            {
                // After &optional, &key or &, parameters and arguments no longer pair by place.
                if (parameters[i] is Symbol { Name: ['&', ..] }) break;
                BindValue(parameters[i], arguments[i]);
            }
        }

        private FileInfo[]? _loadedWith;

        private void BindEach(SExprBase name, SExprBase value)
        {
            if (Destructuring.IsPattern(name)) BindPattern(name, () => Inference.TypeOf(value));
            else
            {
                BindValue(name, value);
                if (name is not Symbol symbol) return;
                Cell(symbol, value);
                NoteInstance(symbol, value);
            }
        }

        private void BindLoop(List loop, IReadOnlyList<SExprBase> bindings)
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

            Inference.BindLoop(loop, carried);
        }

        // The names in a function's vector patterns, and its rest parameter, which is a list of what its type says.
        private void BindParameters(List form, Symbol head)
        {
            var word = Evaluator.Unprefixed(head.Name);
            var parameters = DefinitionHeads.IsLambda(word) && form.Count > 1 ? BindingList.Items(form[1])
                : (DefinitionHeads.IsDefn(word) || word == "defmacro") && form.Count > DefnLayout.ParametersAt(form)
                    ? BindingList.Items(form[DefnLayout.ParametersAt(form)])
                    : null;
            if (parameters is null) return;
            foreach (var pattern in parameters.OfType<VectorValue>())
                BindPattern(pattern, () => null);
            var rest = Array.FindIndex(parameters.ToArray(), Evaluator.IsRestMarker);
            if (rest < 0 || rest + 1 >= parameters.Count) return;
            var (written, type) = parameters[rest + 1] is List annotated && TypeSyntax.IsAnnotated(annotated)
                ? TypeSyntax.Split(annotated)
                : (parameters[rest + 1], null);
            if (written is not Symbol name || DeclarationOf(name) is not { } at) return;
            // That it is a list is plain from the &, so no hint says so.
            _obvious.Add(at);
            Inference.Bind(at, () =>
            {
                var item = type is not null && _typeSource.ReadType(type, []) is { } read ? read : TypeExpr.Any;
                return new(new NamedType("List", item), $"{name.Name} gathers the arguments after &");
            });
        }

        private void NoteInstance(Symbol name, SExprBase value)
        {
            if (value is List { Count: >= 2, First: Symbol { Name: "new" } made } call && call[1] is Symbol type
                && _typeSource.IsLanguage(made) && DeclarationOf(name) is { } at)
                _instances[at] = type.Name;
        }

        // An atom or agent that the file only reads and writes by name holds what is written to it.
        private void Cell(Symbol name, SExprBase value)
        {
            // An agent's error handler is given the agent, and may write what cannot be followed. Any argument after the
            // value can be one, so an agent that has them is left.
            if (value is List { Count: >= 2, First: Symbol { Name: "atom" or "agent" } cell } made && _typeSource.IsLanguage(cell)
                && (cell.Name == "atom" || made.Count == 2)
                && DeclarationOf(name) is { } at
                && (file.ModuleName is null ? !SharedWithAnotherFile(name.Name, at) : !file.Exports.Contains(name.Name)))
                _cells[at] = (name, made[1], cell.Name == "agent");
        }

        // A file with no module shares its globals with the files that are loaded with it, which may write to them.
        private bool SharedWithAnotherFile(string name, int at) =>
            file.Definitions.Any(d => d.NameStart == at)
            && (_loadedWith ??= [.. server.LoadedWith(file)]).Any(other => Mentions(other.Text, Syntax.Of(other.Text).Top, name));

        private static bool Mentions(string text, IEnumerable<Node> nodes, string name) =>
            nodes.Any(n => n.Kind == NodeKind.Atom
                ? text.AsSpan(n.Start, n.End - n.Start).SequenceEqual(name)
                : Mentions(text, n.Children, name));

        private void BindCells()
        {
            var cells = _cells.Where(c => _boundCells.Add(c.Key)).ToArray();
            if (cells.Length == 0) return;
            var uses = new Dictionary<int, int>();
            var writes = cells.ToDictionary(c => c.Key, _ => new System.Collections.Generic.List<List>());
            foreach (var (form, headIsLocal, _, _) in Judged)
            {
                if (headIsLocal || form is not { Count: >= 2, First: Symbol head }
                    || head.Name is not ("deref" or "reset!" or "swap!" or "compare-and-set!" or "send" or "send-off"
                        or "restart-agent" or "agent-error" or "await" or "await-for")
                    || !_typeSource.IsLanguage(head)) continue;
                // The agents that await and await-for are given are only waited for.
                var waits = head.Name is "await" or "await-for";
                var targets = waits ? form.Rest.Skip(head.Name == "await" ? 0 : 1) : [form[1]];
                foreach (var target in targets.OfType<Symbol>())
                    if (OnlyDeclaration(target) is { } at && writes.TryGetValue(at, out var written)
                        && (_cells[at].IsAgent
                            ? waits || head.Name is "deref" or "send" or "send-off" or "restart-agent" or "agent-error"
                            : head.Name is "deref" or "reset!" or "swap!" or "compare-and-set!"))
                    {
                        uses[at] = uses.GetValueOrDefault(at) + 1;
                        if (!waits && head.Name is not ("deref" or "agent-error")) written.Add(form);
                    }
            }

            foreach (var (at, (name, start, isAgent)) in cells)
                if (resolver.Resolve(at) is { } resolution
                    && resolution.Occurrences.Count(o => !o.IsDeclaration) == uses.GetValueOrDefault(at))
                    Inference.BindCell(at, name, start, isAgent ? "an agent" : "an atom", writes[at]);
        }

        private void SetLocal(SExprBase name, SExprBase value)
        {
            // One that starts as nil is most often set before it is used, which the types cannot show.
            if (value is not NilValue && name is Symbol { Position.IsKnown: true } symbol && IsAssigned(symbol)
                && ResolutionOf(symbol) is { } resolution
                && resolution.Occurrences.Count(o => o.IsDeclaration) == 1)
                _setLocals.Add((resolution.Declaration!.Range.Start, symbol, value));
        }

        // A local that only set! writes to holds what it starts as or what is written.
        private void BindSetLocals()
        {
            var locals = _setLocals.ToArray();
            _setLocals.Clear();
            if (locals.Length == 0) return;
            var written = locals.ToDictionary(l => l.At, _ => new System.Collections.Generic.List<SExprBase>());
            var hidden = new HashSet<int>();
            foreach (var (form, headIsLocal, _, _) in Judged)
            {
                if (headIsLocal || form.First is not Symbol head) continue;
                if (_typeSource.IsLanguage(head))
                {
                    if (form is { Count: 3 } && head.Name == "set!" && form[1] is Symbol target
                        && OnlyDeclaration(target) is { } at && written.TryGetValue(at, out var values))
                        values.Add(form[2]);
                }
                // A macro of the program's may set! a name that it is given.
                else if (_typeSource.IsMacro(head))
                    foreach (var given in form.Rest.SelectMany(SymbolsWithin))
                        if (OnlyDeclaration(given) is { } passed) hidden.Add(passed);
            }

            foreach (var (at, name, start) in locals)
                if (!hidden.Contains(at) && _typedSetLocals.Add(at))
                    Inference.BindSetLocal(at, name, start, written[at]);
        }

        private void BindValue(SExprBase name, SExprBase value)
        {
            if (name is not Symbol symbol || DeclarationOf(symbol) is not { } at) return;
            Inference.BindValue(at, symbol, value);
            if (TypeSyntax.IsLiteral(value)) _obvious.Add(at);
        }

        // Where a pattern's names hold what is not nil, its type is that of what is there.
        private void BindPattern(SExprBase pattern, Func<Inferred?> given, bool matching = false) => Inference.BindPattern(pattern, given, (name, type) =>
        {
            if (DeclarationOf(name) is { } at) Inference.Bind(at, type);
        }, matching);
    }
}
