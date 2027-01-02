namespace Lispish.LanguageServer;

// Rules for values that are tested, assigned or returned.
internal sealed partial class Server
{
    // The types that a question about a type is written with are read only when it runs.
    private sealed class ExpectedTypesRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            foreach (var (form, headIsLocal, _, span) in Judged)
                if (!headIsLocal && form is { Count: 3, First: Symbol { Name: "expect" or "matches?" or "explain" or "fits?" } asked }
                    && !Skipped.Holds(span) && !Thrown.Holds(span) && TypeSource.IsLanguage(asked))
                {
                    var named = Context.Named(File, Lists, unknown: true);
                    // A local may hold a type.
                    TypeExpr UnlessLocal(Symbol symbol) =>
                        symbol.Position.IsKnown && ByStart.TryGetValue(Index.Offset(symbol.Position), out var use) && use.IsLocal
                            ? TypeExpr.Any
                            : named(symbol);
                    Context.Read(form[1], UnlessLocal);
                    if (asked.Name == "fits?") Context.Read(form[2], UnlessLocal);
                }
        }
    }

    // The values that a form binds or tests.
    private sealed class ConditionsRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            foreach (var (written, _, _, _) in Resolver.Calls)
            {
                if (!written.Position.IsKnown) continue;
                var start = Index.Offset(written.Position);
                var span = new TextRange(start, Parser.EndOfExpression(Text, start) ?? start + 1);
                if (Opaque.Holds(span) || Skipped.Holds(span) || Context.Headers.Contains(start) || Context.Metadata.Holds(span)
                    || Lists.At(start) is not { IsEmpty: false, First: Symbol head } form
                    || !ReadsAValue.Contains(head.Name)
                    || File.Named(head.Name).Any())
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
                             && Context.Judgements.Raised(test, tested.Type, new NamedType("Boolean"), tested.Lookup) is { } raised)
                        Context.Report(Evaluator.NotConditionType(test, form, tested), raised);
            }
        }

        private bool IsNothing(SExprBase code) => Evaluator.GivesNothing(code)
            && !File.Named(((Symbol)((List)code).First).Name).Any();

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
    }

    // What set! and def give a name of a declared type.
    private sealed class AssignmentsRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            var starts = new Lazy<Dictionary<int, (Symbol Name, SExprBase Value)>>(Starts);
            var changes = Policy.Asks(Question.ChangedType);
            foreach (var (form, headIsLocal, _, span) in Judged)
            {
                if (headIsLocal || Skipped.Holds(span) || Thrown.Holds(span)) continue;
                // (.SetValue array value index...)
                if (form is { Count: >= 4, First: Symbol { Name: ".SetValue" } }
                    && ArrayItem(form[1]) is { } stored
                    && Unfit(".SetValue", stored, form[2], form) is { } unfit)
                    Report(unfit);
                if (form is not { Count: 3, First: Symbol { Name: "set!" } setter } || !TypeSource.IsLanguage(setter))
                    continue;
                if (PropertyOf(form[1]) is var (owner, property))
                {
                    if (Context.AssignedProperty(owner, property) is { } held)
                    {
                        if (!DotNet.WidensNumber(form[2], KnownAs(form[2])?.Type, TypeRules.Carry(held.Declared.Type).Carrier))
                            JudgeDeclared(held.Declared, form, held.TakesNil);
                    }
                    else if (KnownAs(owner)?.Type is { } owned && DotNet.ExactTypes(owned) is [var type])
                        JudgeDotNetProperty(type, property, form);
                    continue;
                }

                // The key is judged as the place is read.
                if (form[1] is List { Count: 3, First: Symbol { Name: ".Item" }, Rest.First: var collection }
                    && KnownAs(collection) is { } written
                    && (DictionaryTypes.Of(written.Type)?.Value ?? DictionaryTypes.ItemOfList(written.Type)) is { } value)
                {
                    // A type variable may stand for anything, nil included.
                    if (!Unify.HasVariables(value)
                        && !DictionaryTypes.Widens(written.Type, value, form[2], KnownAs(form[2])?.Type))
                        JudgeDeclared(new DeclaredParameter("value", value, value.ToString(), written.At), form, takesNil: false);
                    continue;
                }

                if (form[1] is List { Count: 3, First: Symbol { Name: ".Item" }, Rest.First: var array }
                    && ArrayItem(array) is { } item)
                {
                    JudgeDeclared(item, form, takesNil: false);
                    continue;
                }

                if (form[1] is not Symbol { Position.IsKnown: true } target
                    || Resolver.Resolve(Index.Offset(target.Position)) is not { Declaration: { } declaration } resolution
                    || resolution.Occurrences.Count(o => o.IsDeclaration) != 1)
                    continue;
                var at = declaration.Range.Start;
                // A member's parameter may take nil where .NET says so, which its declaration here does not.
                if (Context.AssignedAt.TryGetValue(at, out var member))
                    JudgeDeclared(member.Declared, form, member.TakesNil);
                else if (Context.DeclaredAt.GetValueOrDefault(at) is { } assigned)
                    JudgeDeclared(assigned, form, takesNil: false);
                else if (changes && starts.Value.TryGetValue(at, out var start))
                    JudgeStarted(target, start, form);
            }

            foreach (var (name, form) in Context.ValueDefinitions)
                if (form[2].Position.IsKnown && !Thrown.Holds(new TextRange(Index.Offset(form[2].Position), Index.Offset(form[2].Position)))
                    // A name that is defined twice may be declared another type each time.
                    && Context.DeclaredAt.GetValueOrDefault(Index.Offset(name.Position)) is { } defined)
                    Judge("def", defined, form[2], form);
        }

        // What a write into an array that is declared (Array T) should be, where strict mode asks.
        private DeclaredParameter? ArrayItem(SExprBase array) =>
            Policy.Asks(Question.ArrayWrite) && KnownAs(array) is { Why: null, FoundBy: null } known
            && TypeSubstitution.WithoutNil(known.Type) is NamedType { Name: "Array", Arguments: [var item] }
            && !Unify.HasVariables(item)
                ? new DeclaredParameter("item", item, item.ToString(), known.At)
                : null;

        // The object and the property of (.Name object) or object.Name.
        private static (Symbol Owner, string Property)? PropertyOf(SExprBase place) => place switch
        {
            List { Count: 2, First: Symbol { Name: ['.', .. var name] }, Rest.First: Symbol owner } => (owner, name),
            Symbol symbol when symbol.Name.Split('.') is [{ Length: > 0 } owner, { Length: > 0 } name] =>
                (new Symbol(owner) { Position = symbol.Position }, name),
            _ => null
        };

        private void JudgeDeclared(DeclaredParameter declared, List form, bool takesNil)
        {
            if (takesNil && KnownAs(form[2])?.Type.Equals(TypeExpr.Nil) == true) return;
            Judge("set!", declared, form[2], form);
        }

        // A member that the type has not is reported with the other members.
        private void JudgeDotNetProperty(Type type, string name, List form)
        {
            if (DotNet.WritableTarget(type, name) is not var (found, target)) return;
            var owner = DotNet.NameOf(type);
            if (target is null)
            {
                Refuse(form[1].Position, $"{owner}.{name} can only be read",
                    $"Remove the set!, or make a new {owner} with the value you want.");
                return;
            }

            var value = form[2];
            if (!value.Position.IsKnown || value is Symbol or List or VectorValue or SetValue or MapValue
                || DotNet.TryConvert(value, target, out _) && !(value is NilValue && DotNet.RefusesNil(found)))
                return;
            Refuse(value.Position, $"{owner}.{name} cannot be set to {value.ToSyntax()}",
                $"Give {name} a value of type {Blamed.TypeName(target)}.");
        }

        private void Refuse(SourcePosition at, string message, string hint) =>
            Emit(new Diagnostic("Cannot be set") { Primary = new Label(at, message), Hint = hint },
                at, message, "wrong-type");

        private static bool HoldsNil(TypeExpr type) =>
            type.Equals(TypeExpr.Nil) || type is NamedType named && named.Arguments.Any(HoldsNil);

        // What each name of a let or a loop is first bound to.
        private Dictionary<int, (Symbol Name, SExprBase Value)> Starts()
        {
            var starts = new Dictionary<int, (Symbol, SExprBase)>();
            foreach (var (form, headIsLocal, _, _) in Judged)
                if (!headIsLocal && form is { Count: > 2, First: Symbol { Name: "let" or "loop" } head }
                    && TypeSource.IsLanguage(head) && BindingList.Items(form[1]) is { } bindings)
                    for (var i = 0; i + 1 < bindings.Count; i += 2)
                        if (bindings[i] is Symbol { Position.IsKnown: true } name)
                            starts[Index.Offset(name.Position)] = (name, bindings[i + 1]);
            return starts;
        }

        // A program that changes the type of a name runs, so only strict mode says so.
        private void JudgeStarted(Symbol target, (Symbol Name, SExprBase Value) start, List form)
        {
            if (Inference.TypeOf(start.Value) is not { } began || KnownAs(form[2]) is not { } given) return;
            var type = SumTypes.Widened(began.Type);
            // What holds nil may be filled in later.
            if (type.Equals(TypeExpr.Any) || HoldsNil(type) || given.Type.Equals(TypeExpr.Nil)
                || Unify.HasVariables(type) || !Relations.Refuses(given.Type, type))
                return;
            Report(Evaluator.TypeChanged(start.Name, type, given.Type, form[2]));
        }
    }

    // What the bodies of functions and members give, against what they are declared to return.
    private sealed class ResultsRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            CheckVariables();
            CheckWritten();
            CheckBranches();
            CheckMembers();
            CheckTasks();
        }

        // A bare call of an async function gives its task, also where it is the result of an async function.
        private void CheckTasks()
        {
            foreach (var (closure, last) in Context.AsyncResults)
                foreach (var (call, head) in AsyncCalls(last))
                    if (call.Position.IsKnown && !Thrown.Holds(new TextRange(Index.Offset(call.Position), Index.Offset(call.Position)))
                        && Context.Judgements.Raised(call, new NamedType(TypeNames.Task, TypeExpr.Any), closure.Returns!.Type)
                            == Question.NeverFits)
                        Report(Evaluator.TaskResult(closure.Name ?? "the function", closure.Returns, call, head));
        }

        private IEnumerable<(List Call, Symbol Head)> AsyncCalls(SExprBase code)
        {
            if (code is not List { IsEmpty: false, First: Symbol head } call) return [];
            if (TypeSource.IsLanguage(head) && Inference.Results(head.Name, call) is { } results)
                return (head.Name == "and" ? results.TakeLast(1) : results).SelectMany(AsyncCalls);
            return TypeSource.CalleeOf(head) is Callable.Program { Closure.IsAsync: true } ? [(call, head)] : [];
        }

        private void CheckVariables()
        {
            foreach (var (closure, last) in Context.GenericResults)
            {
                _rebound.Clear();
                foreach (var (code, theirs) in Ends(last, NotConcrete(closure)))
                {
                    if (!code.Position.IsKnown || Thrown.Holds(new TextRange(Index.Offset(code.Position), Index.Offset(code.Position))))
                        continue;
                    var literal = TypeSyntax.IsLiteral(code) || code is VectorValue or MapValue or SetValue;
                    var given = literal ? null
                        : Policy.Asks(Question.UnknownValue) && MayBeAnything(closure, code, theirs) ? TypeExpr.Any
                        : Given(code, theirs) is { } other && !other.Equals(TypeExpr.Any) ? other
                        : null;
                    if (!literal && (given is null || given.Equals(closure.Returns!.Type)
                                     || !given.Equals(TypeExpr.Any) && given is not TypeVariable && Unify.HasVariables(given)))
                        continue;
                    Report(Evaluator.NotOfVariable(closure.Name ?? "the function", closure.Returns!, code, given));
                }
            }
        }

        // The names that a let binds on the way to what is returned, which are no longer the parameters of those names.
        private readonly HashSet<string> _rebound = [];

        // Whether what is returned is declared or inferred to take any value, so that nothing makes it of the variable.
        private bool MayBeAnything(ClosureValue closure, SExprBase code, HashSet<string> theirs)
        {
            if (code is Symbol named)
            {
                if (Reassigned.Contains(named.Name)) return false;
                if (Context.DeclaredAs(code) is { } declared) return declared.Type.Equals(TypeExpr.Any);
                var at = _rebound.Contains(named.Name) ? -1 : closure.Parameters.IndexOf(named.Name);
                // What is after & is a list, whatever it holds.
                if (at >= 0 && !(closure.IsVariadic && at == closure.Required + closure.OptionalCount)
                    && closure.Types?.Each[at] is null)
                    return true;
            }
            // A call that is given such a value may give it back.
            else if (Mentions(code, theirs)) return false;

            return KnownAs(code)?.Type.Equals(TypeExpr.Any) == true;
        }

        // The parameters that may hold a value of a type variable: those not declared to be of one type.
        private static HashSet<string> NotConcrete(ClosureValue closure) =>
        [
            .. closure.Parameters.Where((_, i) => closure.Types?.Each[i] is not { Type: var type }
                                                  || type.Equals(TypeExpr.Any) || Unify.HasVariables(type))
        ];

        // The expressions that a body's last one may give, through if, do and let, each with the names that may hold a
        // value of a type variable there.
        private IEnumerable<(SExprBase Code, HashSet<string> Theirs)> Ends(SExprBase code, HashSet<string> theirs)
        {
            if (code is not List { Count: > 1, First: Symbol head } form || !TypeSource.IsLanguage(head))
                return [(code, theirs)];
            switch (head.Name)
            {
                // A test of such a value may find out what it is, so its branches are left alone.
                case "if" when form.Count is 3 or 4:
                    return Mentions(form[1], theirs) ? [] : form.Skip(2).SelectMany(branch => Ends(branch, theirs));
                case "cond":
                    var results = new System.Collections.Generic.List<(SExprBase, HashSet<string>)>();
                    for (var i = 1; i + 1 < form.Count && !Mentions(form[i], theirs); i += 2)
                        results.AddRange(Ends(form[i + 1], theirs));
                    return results;
                case "match" when form.Count > 3:
                    var clauses = Inference.MatchClauses(form);
                    // As with if, a test of such a value may find out what it is.
                    if (Mentions(form[1], theirs)
                        || clauses.Any(c => Mentions(c.Pattern, theirs) || c.Guard is { } guard && Mentions(guard, theirs)))
                        return [];
                    return clauses.SelectMany(c => Ends(c.Result, theirs));
                case "do":
                    return Ends(form[form.Count - 1], theirs);
                case "let" when form.Count > 2 && BindingList.Items(form[1]) is { } bindings:
                    var inner = new HashSet<string>(theirs);
                    for (var i = 0; i + 1 < bindings.Count; i += 2)
                    {
                        var held = Mentions(bindings[i + 1], inner);
                        foreach (var name in Destructuring.Names(bindings[i]))
                        {
                            _rebound.Add(name.Name);
                            if (held || Reassigned.Contains(name.Name)) inner.Add(name.Name);
                            else inner.Remove(name.Name);
                        }
                    }

                    return Ends(form[form.Count - 1], inner);
                default:
                    return [(code, theirs)];
            }
        }

        private static bool Mentions(SExprBase code, HashSet<string> names) => code switch
        {
            Symbol symbol => names.Contains(symbol.Name),
            List list => list.Any(part => Mentions(part, names)),
            _ => BindingList.Items(code) is { } items ? items.Any(part => Mentions(part, names))
                : code is MapValue or SetValue
        };

        // The type of what is not written out, where it is one that a value of a type variable cannot have.
        private TypeExpr? Given(SExprBase code, HashSet<string> theirs)
        {
            // A name that set! writes to may hold another value by the time it is returned.
            if (code is Symbol named && Context.IsAssigned(named)) return null;
            if (code is Symbol && Context.DeclaredAs(code) is { } declared) return declared.Type;
            // A call that is given such a value may give it back, whatever is worked out of it.
            if (Mentions(code, theirs)
                && !(code is List { First: Symbol { Name: "str" or "format" or "count" } maker } && TypeSource.IsLanguage(maker)))
                return null;
            var type = KnownAs(code)?.Type;
            return type is null || type.Equals(TypeExpr.Nil) || type is NamedType { Name: "Nothing" } ? null : type;
        }

        private void CheckWritten()
        {
            foreach (var (closure, form, last) in Context.WrittenResults)
                if (last.Position.IsKnown && !Thrown.Holds(new TextRange(Index.Offset(last.Position), Index.Offset(last.Position))))
                    Judge(closure.Name ?? "the function", closure.Returns!, last, form, converts: true);
        }

        private void CheckBranches()
        {
            // In a match on a declared (Expr T), each case that says what it makes says what T is in its branch.
            if (Policy.Asks(Question.ResultOfBranch))
                foreach (var (closure, form, last) in Context.VariableResults)
                    foreach (var (code, said) in BranchResults(closure, last))
                        if (code.Position.IsKnown && !Thrown.Holds(new TextRange(Index.Offset(code.Position), Index.Offset(code.Position)))
                            && Unfit(closure.Name ?? "the function",
                                new DeclaredParameter("the result", said, Unify.Show(said), closure.Returns!.At), code, form, converts: true) is { } wrong)
                            Report(wrong);
        }

        private static IEnumerable<(SExprBase Result, TypeExpr Said)> BranchResults(ClosureValue closure, List written)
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

        private void CheckMembers()
        {
            foreach (var member in Context.Bodies)
            {
                if (member.Returns is not { } written || member.Body is not [.., var last] || !last.Position.IsKnown
                    || !member.Written.Position.IsKnown)
                    continue;
                var (meant, at) = Context.Read(written, Context.Named(File, Lists, quiet: true));
                if (meant.Equals(TypeExpr.Any)
                    || Thrown.Holds(new TextRange(Index.Offset(member.Written.Position), Index.Offset(member.Written.Position))))
                    continue;
                var returns = TypeRules.Carry(meant).Carrier;
                var result = new DeclaredParameter(Evaluator.TheResult, meant, Unify.Show(meant), member.ReturnsElsewhere ? default : at);
                // What may be refused for a container it holds need not be refused by its type.
                if (!DotNet.DropsResult(returns)) JudgeContainers(member.Name, result, last);
                if (DotNet.DropsResult(returns) || DotNet.WidensNumber(last, KnownAs(last)?.Type, returns)
                    || KnownAs(last) is { } given && (given.Type.Equals(TypeExpr.Nil) && DotNet.TakesNilResult(returns)
                        || Context.Judgements.Raised(last, given.Type, meant, given.Lookup,
                            Evaluator.IsDeclared(given), given.Branched) is not { } raised
                        || raised is Question.MayBeNil or Question.NilFromLookup && DotNet.TakesNilResult(returns)))
                    continue;
                if (Unfit(member.Name, result, last, member.Written, converts: true) is { } wrong)
                    Report(member.Base is { } inherited ? Inherited(wrong, member, inherited) : wrong);
            }
        }

        // The member has no :returns of its own to change.
        private static EvalException Inherited(EvalException wrong, Server.Member member, SExprBase inherited)
        {
            if (wrong.Diagnostic is not { Title: "Wrong result" } said) return wrong;
            var from = inherited.ToSyntax();
            var name = member.Property ?? member.Name;
            return new EvalException(wrong.Detail, wrong.Position)
            {
                Explain = _ => said with
                {
                    ExpectedIntro = $"{from} declares that {name} gives:",
                    Hint = $"Make {name} give a value that {from} allows."
                }
            };
        }
    }

    // What the shape of a macro says each expression of a call gives. The conditions of the language's own forms are
    // told as conditions, by ConditionsRule.
    private sealed class ShapesRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            foreach (var (form, headIsLocal, _, span) in Judged)
            {
                if (headIsLocal || Skipped.Holds(span) || Thrown.Holds(span) || form.First is not Symbol head) continue;
                var tests = TypeSource.IsLanguage(head) && ReadsAValue.Contains(head.Name);
                foreach (var (code, part, type) in Inference.Expected(form))
                    if (!(tests && type is NamedType { Name: "Boolean" }) && Unfit(head.Name, new DeclaredParameter(part, type, Unify.Show(type), default), code, form) is { } wrong)
                        Report(wrong);
            }
        }
    }
}
