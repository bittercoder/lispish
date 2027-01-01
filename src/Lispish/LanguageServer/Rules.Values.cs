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
                    || File.Definitions.Any(d => d.Name == head.Name))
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
                             && Relations.Refuses(tested.Type, new NamedType("Boolean")))
                        Report(Evaluator.NotConditionType(test, form, tested));
            }
        }

        private bool IsNothing(SExprBase code) => Evaluator.GivesNothing(code)
            && File.Definitions.All(d => d.Name != ((Symbol)((List)code).First).Name);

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
            foreach (var (form, headIsLocal, _, span) in Judged)
                if (!headIsLocal && !Skipped.Holds(span) && !Thrown.Holds(span)
                    && form is { Count: 3, First: Symbol { Name: "set!" } setter } && TypeSource.IsLanguage(setter)
                    && form[1] is Symbol { Position.IsKnown: true } target
                    && Resolver.Resolve(Index.Offset(target.Position)) is { Declaration: { } declaration } resolution
                    && resolution.Occurrences.Count(o => o.IsDeclaration) == 1
                    && Context.DeclaredAt.GetValueOrDefault(declaration.Range.Start) is { } assigned
                    && Evaluator.Unfit("set!", assigned, form[2], form, KnownAs, TypeSource.IsLanguage) is { } refused)
                    Report(refused);

            foreach (var (name, form) in Context.ValueDefinitions)
                if (form[2].Position.IsKnown && !Thrown.Holds(new TextRange(Index.Offset(form[2].Position), Index.Offset(form[2].Position)))
                    // A name that is defined twice may be declared another type each time.
                    && Context.DeclaredAt.GetValueOrDefault(Index.Offset(name.Position)) is { } defined
                    && Evaluator.Unfit("def", defined, form[2], form, KnownAs, TypeSource.IsLanguage) is { } wrong)
                    Report(wrong);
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
        }

        private void CheckVariables()
        {
            foreach (var (closure, last) in Context.GenericResults)
            {
                if (!last.Position.IsKnown || Thrown.Holds(new TextRange(Index.Offset(last.Position), Index.Offset(last.Position))))
                    continue;
                var literal = TypeSyntax.IsLiteral(last) || last is VectorValue or MapValue or SetValue;
                var given = last is Symbol && !literal ? Context.DeclaredAs(last)?.Type : null;
                if (!literal && (given is null || given.Equals(TypeExpr.Any) || given.Equals(closure.Returns!.Type)
                                 || given is not TypeVariable && Unify.HasVariables(given)))
                    continue;
                Report(Evaluator.NotOfVariable(closure.Name ?? "the function", closure.Returns!, last, given));
            }
        }

        private void CheckWritten()
        {
            foreach (var (closure, form, last) in Context.WrittenResults)
                if (last.Position.IsKnown && !Thrown.Holds(new TextRange(Index.Offset(last.Position), Index.Offset(last.Position)))
                    && Evaluator.Unfit(closure.Name ?? "the function", closure.Returns!, last, form, KnownAs, TypeSource.IsLanguage) is { } wrong)
                    Report(wrong);
        }

        private void CheckBranches()
        {
            // In a match on a declared (Expr T), each case that says what it makes says what T is in its branch.
            if (Strict)
                foreach (var (closure, form, last) in Context.VariableResults)
                    foreach (var (code, said) in BranchResults(closure, last))
                        if (code.Position.IsKnown && !Thrown.Holds(new TextRange(Index.Offset(code.Position), Index.Offset(code.Position)))
                            && Evaluator.Unfit(closure.Name ?? "the function",
                                new DeclaredParameter("the result", said, Unify.Show(said), closure.Returns!.At), code, form,
                                KnownAs, TypeSource.IsLanguage) is { } wrong)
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
                    || Thrown.Holds(new TextRange(Index.Offset(member.Written.Position), Index.Offset(member.Written.Position)))
                    // What a void member's body gives is dropped.
                    || meant is NamedType { Name: "void" }
                    // .NET takes nil for a reference.
                    || KnownAs(last) is { } given && (given.Type.Equals(TypeExpr.Nil) || !Relations.Refuses(given.Type, meant)))
                    continue;
                if (Evaluator.Unfit(member.Name, new DeclaredParameter(Evaluator.TheResult, meant, Unify.Show(meant), member.ReturnsElsewhere ? default : at), last, member.Written,
                        KnownAs, TypeSource.IsLanguage) is { } wrong)
                    Report(wrong);
            }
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
                    if (!(tests && type is NamedType { Name: "Boolean" }) && Evaluator.Unfit(head.Name, new DeclaredParameter(part, type, Unify.Show(type), default), code, form,
                            KnownAs, TypeSource.IsLanguage) is { } wrong)
                        Report(wrong);
            }
        }
    }
}
