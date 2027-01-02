namespace Lispish.LanguageServer;

internal sealed partial class Server
{
    // What strict mode asks of a file: that results are declared or can be worked out, and that nothing of unknown type is
    // given to a typed parameter. Nothing here is said of a file that is not strict.
    private sealed class UnknownsRule(CheckContext context) : CheckRule(context)
    {
        // The parameters that are written as a name alone, by where each is declared.
        private readonly Dictionary<int, Symbol> _bare = [];

        public override void Run()
        {
            if (!Policy.Asks(Question.UnknownValue)) return;
            var forms = Context.Judged.Where(j => !Context.Skipped.Holds(j.Span)
                                                   // The names that a server's clauses bind cannot be given types.
                                                   && !Context.Servers.Holds(j.Span))
                .Select(j => (j.Form, j.IsStep, j.HeadIsLocal)).ToList();
            CollectBare(forms.Where(j => !j.HeadIsLocal).Select(j => j.Form));
            foreach (var (form, isStep, headIsLocal) in forms)
            {
                // A step is written without what it is threaded, so it is read with the form that threads it.
                if (isStep || form.First is not Symbol head || !form.Position.IsKnown) continue;
                if (headIsLocal)
                {
                    Held(head, form);
                    continue;
                }

                var word = Evaluator.Unprefixed(head.Name);
                // A declaration of metadata is written like a function and is none.
                if (word == "defmeta") continue;
                if (DefinitionHeads.IsDefn(word) || DefinitionHeads.IsDefine(word)) Result(word, form);
                else if (IsThread(head.Name) && TypeSource.IsLanguage(head)) Threaded(form);
                else if (head.Name == "match" && TypeSource.IsLanguage(head)) continue;
                else Arguments(head, form);
            }

            DeclaredResults();
        }

        // What is returned where :returns declares a type, as an argument is where a parameter does.
        private void DeclaredResults()
        {
            foreach (var (closure, form, last) in Context.WrittenResults)
                Returned(closure.Name ?? "the function", closure.Returns!.Type, last, form.Position, closure.IsAsync);

            foreach (var member in Context.Bodies)
            {
                if (member.Returns is not { } written || member.Body is not [.., var last]) continue;
                var (meant, _) = Context.Read(written, Context.Named(File, Lists, quiet: true));
                if (!DotNet.DropsResult(TypeRules.Carry(meant).Carrier))
                    Returned(member.Name, meant, last, member.Written.Position, isAsync: false);
            }
        }

        private void Returned(string function, TypeExpr wanted, SExprBase last, SourcePosition form, bool isAsync)
        {
            if (!Asks(wanted) || !form.IsKnown || !last.Position.IsKnown) return;
            var at = Index.Offset(form);
            var end = Index.Offset(last.Position);
            if (Context.Servers.Holds(new TextRange(at, at)) || Thrown.Holds(new TextRange(end, end))
                // Where a task is declared, a call of an async function is one.
                || isAsync && GivesTask(last, every: false)
                || wanted is NamedType { Name: TypeNames.Task } && GivesTask(last, every: true) || !IsUnknown(last, out var declaration, out var held))
                return;

            // What is not known inside it has been reported, and is likely why.
            if (Parser.EndOfExpression(Text, end) is { } close
                && Findings.Exists(f => f.Code == "strict" && f.Range.Start >= end && f.Range.End <= close))
                return;

            var said = Blame.ShownWithin(last, 60);
            Report(last, last.Position, said, $"{function}: the result must be {Unify.Show(wanted)}", wanted, declaration, held,
                composed: false, before: "", check: "Check it with expect.");
        }

        // One report of a value that nothing shows to be what is asked for, whether it is handed on or handed back.
        private void Report(SExprBase value, SourcePosition at, string said, string asked, TypeExpr wanted,
            int? declaration, TypeExpr? held, bool composed, string before, string check)
        {
            var label = $"the type of {said} is unknown until it runs";
            var unknown = composed ? "The type of what is threaded in is unknown" : $"The type of `{said}` is unknown";
            if (MissingReply(value) is var (hint, edits))
            {
                Add(new Diagnostic("Unknown value") { Headline = unknown, Primary = new Label(at, label), Text = $"{asked}, and {label}, as {Inference.WhyUnknown(value)}", Hint = hint, Fixes = edits },
                    at, Error);
                return;
            }

            var fixes = Remedies(wanted, value, declaration, composed);
            if (held is not null && SomeCaseOf(held, wanted) is var (union, one))
            {
                var may = $"{said} is {Inference.Article(union)}, which may not be {Inference.Article(one)}";
                Add(new Diagnostic("Value that may not fit")
                {
                    Headline = composed ? null : $"`{said}` may not be {Inference.Article(one)}",
                    Primary = new Label(at, may),
                    Text = $"{asked}, and {may}",
                    Hint = $"Take it apart with match, or check it with {one}? or expect{before}.",
                    Fixes = fixes
                }, at, Error);
                return;
            }

            Add(new Diagnostic("Unknown value")
            {
                Headline = unknown,
                Primary = new Label(at, label),
                Text = $"{asked}, and {label}, as {Inference.WhyUnknown(value)}",
                Hint = declaration is { } own && _bare.ContainsKey(own)
                    ? $"Declare what {said} takes, or check it with expect{(before.Length > 0 ? " or matches?" : "")}{before}."
                    : check,
                Fixes = fixes
            }, at, Error);
        }

        // An async function gives what the task holds, whichever of its last forms gives the task.
        private bool GivesTask(SExprBase code, bool every)
        {
            if (Inference.GivesTask(code)) return true;
            if (code is not List { Count: > 1, First: Symbol head } form || !TypeSource.IsLanguage(head)) return false;
            var tails = head.Name switch
            {
                "do" or "let" or "when" or "unless" => [form.Last()],
                "if" => form.Skip(2),
                "cond" => form.Skip(1).Where((_, i) => i % 2 == 1),
                // After the value come pairs, and case may end in a result of its own.
                "match" or "case" => form.Skip(2).Where((_, i) => i % 2 == 1 || i == form.Count - 3),
                "try" => form.Skip(1).Select(c => c is List { First: Symbol { Name: "catch" } } handler ? handler.Last() : c),
                _ => []
            };
            bool Task(SExprBase tail) => GivesTask(tail, every);
            // Where a task is declared, no other end may give anything else.
            return every ? tails.Any() && tails.All(Task) : tails.Any(Task);
        }

        // Whether nothing says what a value is, where the file could.
        private bool IsUnknown(SExprBase code, out int? declaration, out TypeExpr? held)
        {
            declaration = null;
            held = null;
            if (code is not (Symbol or List { IsEmpty: false }) || !code.Position.IsKnown) return false;
            held = KnownAs(code)?.Type;
            if (held is not null && !held.Equals(TypeExpr.Any) || DeclaredByBadType(code)) return false;
            if (code is Symbol symbol)
            {
                // What set! writes to, with no type declared, may hold anything, and is not asked about.
                if (Context.IsAssigned(symbol)) return false;
                // Only what the file binds: a name of another file or of the library says nothing here.
                declaration = Context.DeclarationOf(symbol);
                var at = declaration;
                return at is not null && !File.Definitions.Any(d => d.NameStart == at && d.Form != "def");
            }

            return ((List)code).First is not Symbol made || !IsUnasked(made);
        }

        private System.Collections.Generic.List<Fix> Remedies(TypeExpr wanted, SExprBase code, int? declaration, bool composed)
        {
            var fixes = new System.Collections.Generic.List<Fix>();
            // What is composed by threading has no text to edit.
            if (composed || !Reads(wanted)) return fixes;
            var written = Written(code);
            fixes.Add(declaration is { } at && _bare.TryGetValue(at, out var named)
                ? new Fix($"Declare {named.Name} as {wanted}",
                    [new Edit(named.Position, named.Name.Length, $"({named.Name} :type {wanted})")], Confidence.Likely)
                : new Fix($"Check it with (expect {wanted} ...)",
                    [new Edit(code.Position, written.Length, $"(expect {wanted} {written})")], Confidence.Likely));
            return fixes;
        }

        private void CollectBare(IEnumerable<List> forms)
        {
            foreach (var form in forms)
            {
                if (form.First is not Symbol head) continue;
                var word = Evaluator.Unprefixed(head.Name);
                if (word == "dotimes" && form.Count > 1 && BindingList.Items(form[1]) is [Symbol counter, ..]
                    && Context.DeclarationOf(counter) is { } counted)
                    Inference.Bind(counted, () => new(new NamedType("Integer")));
                var written = DefinitionHeads.IsLambda(word) && form.Count > 1 ? BindingList.Items(form[1])
                    : DefinitionHeads.IsDefn(word) && form.Count > DefnLayout.ParametersAt(form)
                        ? BindingList.Items(form[DefnLayout.ParametersAt(form)])
                        : null;
                foreach (var parameter in written ?? List.Empty)
                {
                    if (parameter is Symbol { Name: ['&', ..] }) break;
                    if (parameter is Symbol name && Context.DeclarationOf(name) is { } at) _bare[at] = name;
                }
            }
        }

        private void Add(Diagnostic diagnostic, SourcePosition at, int severity)
        {
            if (Context.Server.SeverityOf("strict", severity) is not (> 0 and var shown)) return;
            // What is only offered stays a hint.
            var found = Diagnostics.From(Text, diagnostic, at, diagnostic.Text ?? diagnostic.Title,
                severity == Hint ? Hint : shown, "strict");
            if (Seen.Add((found.Range, found.Message, "strict"))) Findings.Add(found);
        }

        private SourcePosition PositionAt(int offset)
        {
            var (line, character) = Index.PositionOf(offset);
            return new SourcePosition(line + 1, character + 1);
        }

        private string Written(SExprBase code)
        {
            var start = Index.Offset(code.Position);
            return Parser.EndOfExpression(Text, start) is { } end ? Text[start..end] : code.ToSyntax();
        }

        private void Result(string word, List form)
        {
            form = MetaClause.TakeDef(form).Left;
            var (name, parameters, body) = word switch
            {
                _ when DefinitionHeads.IsDefn(word) && form.Count > DefnLayout.ParametersAt(form) + 1 =>
                    (form[1] as Symbol, form[DefnLayout.ParametersAt(form)], form.Last()),
                _ when DefinitionHeads.IsDefine(word) && form.Count > 2 && form[1] is List { IsEmpty: false } signature
                    && !TypeSyntax.IsAnnotated(signature) =>
                    (signature.First as Symbol, signature, form.Last()),
                _ when DefinitionHeads.IsDefine(word) && form.Count == 3 && form[2] is List { Count: > 2, First: Symbol lambda } made
                    && DefinitionHeads.IsLambda(Evaluator.Unprefixed(lambda.Name)) => (form[1] as Symbol, made[1], made.Last()),
                _ => (null, null, null)
            };
            if (name is null || !name.Position.IsKnown || !parameters!.Position.IsKnown || ResultIn(word, form) is not null
                || BindingList.Items(parameters) is { } items && Evaluator.MisplacedReturns(items) is not null)
                return;

            var variables = GenericName.Split(name.Name).Variables;
            var worked = Inference.TypeOf(body!);
            var said = Label(name);
            if (worked is null || worked.Type.Equals(TypeExpr.Any))
            {
                var clause = MissingReply(body!);
                Add(new Diagnostic("Result of unknown type")
                {
                    Headline = $"What `{said}` returns is unknown",
                    Primary = new Label(name.Position, $"what {said} returns is unknown"),
                    Text = $"{said}: strict mode needs to know what it returns, which is unknown as {Inference.WhyUnknown(body!)}",
                    Hint = clause?.Hint ?? "Write :returns and a type after its parameters.",
                    Fixes = clause?.Fixes ?? []
                }, name.Position, Error);
                return;
            }

            // A function that only throws has no result to write.
            if (worked.Type is NamedType { Name: "Nothing" } || !Reads(worked.Type, variables)) return;
            var end = Parser.EndOfExpression(Text, Index.Offset(parameters.Position));
            if (end is not { } after) return;
            Add(new Diagnostic("Result not written")
            {
                Primary = new Label(name.Position, $"{said} returns {worked.Type}, as worked out"),
                Hint = "Write it, so that it is checked and stays so.",
                Fixes = [new Fix($"Write :returns {worked.Type}", [new Edit(PositionAt(after), 0, $" :returns {worked.Type}")],
                    Confidence.Certain)]
            }, name.Position, Hint);
        }

        private static string Label(Symbol name) => GenericName.Split(name.Name).Name;

        // Whether a type that was worked out can be written back.
        private bool Reads(TypeExpr type, IReadOnlyList<string>? variables = null)
        {
            try
            {
                return Parser.ParseAll(type.ToString()) is [var written] && TypeSource.ReadType(written, variables ?? []) is not null;
            }
            catch (ParseException)
            {
                return false;
            }
        }

        // Each step is judged as the call that it makes, with what the steps before it give in its place.
        private void Threaded(List form)
        {
            foreach (var (head, call, before) in Steps(form))
                if (head is Symbol function) Arguments(function, call, before);
        }

        // What is threaded from a step before is in no place of its own in the text.
        private void Arguments(Symbol head, List call, SExprBase? threaded = null)
        {
            switch (TypeSource.CalleeOf(head))
            {
                case null:
                    Held(head, call, threaded);
                    break;
                case Callable.Program { Closure: { Types: { } declared } closure }:
                    foreach (var (at, argument) in Evaluator.Placed(closure, call))
                        if (declared.Each[at] is { } wanted)
                            Unknown(head, closure.Parameters[at], wanted.Type, argument, threaded);
                    break;
                case Callable.Library { Signature: var signature }:
                    foreach (var (name, wanted, argument) in Evaluator.Placed(signature, call))
                        Unknown(head, name, wanted, argument, threaded);
                    break;
                case Callable.Constructor { Record: var record }:
                    var values = call.Rest.ToArray();
                    for (var i = 0; i < values.Length && i < record.Fields.Count; i++)
                        Unknown(head, record.Fields[i].Name, record.Fields[i].Type, values[i], threaded);
                    break;
            }

            if (TypeSource.IsLanguage(head) && GivesItems.Contains(head.Name)) Called(head, call, threaded);
            else Linked(head, call, threaded);
        }

        // A call of a name whose declared type says what it takes.
        private void Held(Symbol head, List call, SExprBase? threaded = null)
        {
            if ((Context.Inference.HeldAs(head) ?? KnownAs(head)?.Type as FunctionType) is not { } function) return;
            foreach (var (place, wanted, argument) in Evaluator.HeldArguments(function, call.Rest.ToArray()))
                Unknown(head, place, wanted, argument, threaded);
        }

        // A signature that names one type variable for the items of a collection and for what a function takes says that
        // the function is given those items.
        private void Linked(Symbol head, List call, SExprBase? threaded)
        {
            var arguments = call.Rest.ToArray();
            var language = TypeSource.IsLanguage(head);
            // sort-by declares no such variable, and reduce with no start takes its start from the items.
            if (language && head.Name == "sort-by")
            {
                if (arguments.Length is 2 or 3) Each(head, Inference.TakenBy(arguments[0]), 0, arguments[^1], threaded);
                return;
            }

            if (language && head.Name == "reduce" && arguments.Length == 2)
            {
                var taken = Inference.TakenBy(arguments[0]);
                Each(head, taken, 0, arguments[1], threaded);
                Each(head, taken, 1, arguments[1], threaded);
                return;
            }

            var placed = TypeSource.CalleeOf(head) switch
            {
                Callable.Program { Closure: { Types: { } declared } closure } => Evaluator.Placed(closure, call)
                    .Where(p => declared.Each[p.Parameter] is not null)
                    .Select(p => (Wanted: declared.Each[p.Parameter]!.Type, p.Argument)).ToList(),
                // Read from the signature, as Placed leaves out the type variables.
                Callable.Library { Signature: var signature } when signature.Accepts(arguments.Length) => arguments
                    .Zip(signature.Parameters)
                    .Where(p => p.Second.Type is not null && p.Second.Kind != ParameterKind.Key)
                    .Select(p => (Wanted: p.Second.Type!, Argument: p.First)).ToList(),
                _ => []
            };
            foreach (var (wanted, function) in placed)
            {
                if (TypeSubstitution.WithoutNil(wanted) is not FunctionType { Parameters: var parameters }) continue;
                var taken = Inference.TakenBy(function);
                for (var i = 0; i < parameters.Count; i++)
                {
                    if (parameters[i] is not TypeVariable variable) continue;
                    foreach (var (other, argument) in placed)
                    {
                        if (ItemVariable(other) == variable.Name) Each(head, taken, i, argument, threaded);
                        else if (other.Equals(variable) && Inference.ParameterAt(taken, i) is { } own)
                            Unknown(head, own.Name, own.Type, argument, threaded);
                    }
                }
            }
        }

        private void Each(Symbol head, IReadOnlyList<Inference.TakenParameter> parameters, int at, SExprBase collection,
            SExprBase? threaded)
        {
            if (Inference.ParameterAt(parameters, at) is { } taken) UnknownItems(head, taken, collection, threaded);
        }

        private static string? ItemVariable(TypeExpr type) => TypeSubstitution.WithoutNil(type) is NamedType
        {
            Name: "List" or "Vector" or "Set" or "Seq" or "LazySeq" or "Array", Arguments: [TypeVariable item]
        }
            ? item.Name
            : null;

        // The functions of the language that call the function that they are given with items.
        private static readonly HashSet<string> GivesItems = new(StringComparer.Ordinal)
            { "apply", "map", "mapcat", "filter", "remove" };

        private void Called(Symbol head, List call, SExprBase? threaded)
        {
            var arguments = call.Rest.ToArray();
            if (arguments.Length < 2) return;
            var parameters = Inference.TakenBy(arguments[0]);
            if (head.Name != "apply")
            {
                for (var i = 1; i < arguments.Length; i++)
                    if (Inference.ParameterAt(parameters, i - 1) is { } taken)
                        UnknownItems(head, taken, arguments[i], threaded);
                return;
            }

            var (placed, spread) = Inference.Spread(arguments[1..]);
            for (var i = 0; i < placed.Count; i++)
                if (Inference.ParameterAt(parameters, i) is { } taken)
                    Unknown(head, taken.Name, taken.Type, placed[i], threaded);
            if (spread is not null
                && Inference.Spreading(parameters, placed.Count).FirstOrDefault(p => Asks(p.Type)) is { } first)
                UnknownItems(head, first, spread, threaded);
        }

        private void UnknownItems(Symbol head, Inference.TakenParameter taken, SExprBase collection, SExprBase? threaded)
        {
            if (!Asks(taken.Type) || collection is not (Symbol or List { IsEmpty: false })
                || (KnownAs(collection)?.Type is { } held && !HoldsUnknown(held))
                // A name that the file does not bind is reported as that, if at all.
                || collection is Symbol name && Context.DeclarationOf(name) is null
                || DeclaredByBadType(collection))
                return;
            var composed = ReferenceEquals(collection, threaded);
            var at = composed || !collection.Position.IsKnown ? head.Position : collection.Position;
            // One that is unknown as a whole may have been said already.
            if (!at.IsKnown) return;
            var offset = Index.Offset(at);
            if (Findings.Exists(f => f.Code == "strict" && f.Range.Start == offset)) return;
            var said = composed ? "what is threaded in" : Blame.ShownWithin(collection, 60);
            var wanted = Unify.Show(taken.Type);
            var unknown = $"the type of each item of {said} is unknown until it runs";
            Add(new Diagnostic("Unknown value")
            {
                Primary = new Label(at, unknown),
                Text = $"{head.Name}: {taken.Called}'s {taken.Name} takes {Inference.Article(wanted)}, and {unknown}",
                Hint = $"Declare what {said} holds, or check each item with expect."
            }, at, Error);
        }

        // Whether a collection says nothing of its items. One that is not a sequence is not asked about.
        private static bool HoldsUnknown(TypeExpr type) => TypeSubstitution.WithoutNil(type) switch
        {
            var any when any.Equals(TypeExpr.Any) => true,
            NamedType { Name: "List" or "Vector" or "Set" or "Seq" or "LazySeq", Arguments: var items } =>
                items.All(i => i.Equals(TypeExpr.Any)),
            _ => false
        };

        // Whether a parameter of a type asks anything of what it is given.
        private static bool Asks(TypeExpr type) => !type.Equals(TypeExpr.Any) && !Unify.HasVariables(type) && type switch
        {
            FunctionType => false,
            NamedType { Name: "Function" } => false,
            // The checker reads a class of the file's as Any, which :exact or :derived on it asks nothing more of.
            BoundedType bounded when ClassConstraints.ModeOf(bounded) is not null && bounded.Type.Equals(TypeExpr.Any) => false,
            // (or Object nil) is every value there is.
            UnionType union when union.Choices.Contains(TypeExpr.Nil)
                                 && union.Choices.Any(c => c is NamedType { Name: "Object" }) => false,
            UnionType union => union.Choices.All(Asks) || union.Choices.All(c => c.Equals(TypeExpr.Nil) || Asks(c)),
            _ => true
        };

        // A name whose declared type is already reported as wrong is not reported again as unknown.
        private bool DeclaredByBadType(SExprBase code) => code switch
        {
            // Most files have no bad type, so the declaration is only looked for where one has been reported.
            Symbol symbol => Findings.Exists(IsBadType) && Context.DeclarationOf(symbol) is { } at && at > 0
                && Text[at - 1] == '(' && Parser.EndOfExpression(Text, at - 1) is { } end
                && Findings.Exists(f => IsBadType(f) && f.Range.Start >= at && f.Range.Start < end),
            List list => list.Any(DeclaredByBadType),
            _ => false
        };

        private static bool IsBadType(Finding finding) => finding.Code is "unknown-type" or "Bad type";

        private void Unknown(Symbol function, string parameter, TypeExpr wanted, SExprBase argument, SExprBase? threaded)
        {
            if (wanted is DeclaredProtocol { Protocol: var protocol }) Satisfies(function, parameter, protocol, argument);
            if (!Asks(wanted) || !IsUnknown(argument, out var declaration, out var held)) return;
            var composed = ReferenceEquals(argument, threaded);

            var said = composed ? "what is threaded in" : Blame.ShownWithin(argument, 60);
            Report(argument, composed ? function.Position : argument.Position, said,
                $"{function.Name}: {parameter} takes {Inference.Article(Unify.Show(wanted))}", wanted, declaration, held,
                composed, " before the call", "Check it with expect, or ask with matches? before the call.");
        }

        // What to say of a reply of a server whose clause does not say what it replies with, with the edit that would say
        // it where that can be worked out. Null for other code.
        private (string Hint, System.Collections.Generic.List<Fix> Fixes)? MissingReply(SExprBase code)
        {
            if (code is List { Count: 2, First: Symbol { Name: "await" } } waited) code = waited[1];
            if (code is not List call || Inference.CalledServer(call) is not var (server, clauses)
                || clauses.FirstOrDefault(c => c.Replies is null) is not { } clause
                // One that is written and cannot be read is reported where it is.
                || clause.TypeWritten is not null)
                return null;

            var fixes = new System.Collections.Generic.List<Fix>();
            var values = clause.Body.SelectMany(ReplyClause.Replied).Select(v => Inference.TypeOf(v)?.Type).ToList();
            if (IsHere(clause) && values.Count > 0
                && values.All(t => t is not null && !t.Equals(TypeExpr.Any))
                && TypeSubstitution.Union([.. values!]) is var type && Reads(type)
                && clause.Written[2].Position.IsKnown
                && Parser.EndOfExpression(Text, Index.Offset(clause.Written[2].Position)) is { } after)
                fixes.Add(new Fix($"Write :returns {type} in the clause",
                    [new Edit(PositionAt(after), 0, $" :returns {type}")], Confidence.Likely));
            return ($"Write :returns and a type after the state name of the {server.Name} clause that takes {clause.Pattern.ToSyntax()}.",
                fixes);
        }

        private bool IsHere(ReplyClause clause) =>
            clause.Written.Position.IsKnown
            && Lists.At(Index.Offset(clause.Written.Position)) is { } written
            && written.ToSyntax() == clause.Written.ToSyntax();

        // A union and the case of it that is wanted, where that is what is known of a value and asked of it. A union with
        // no type parameters has no type to judge by, only its declaration.
        private static (string Union, string Case)? SomeCaseOf(TypeExpr held, TypeExpr wanted) =>
            held.Declared is { Definition: { Kind: TypeDefKind.Sum } sum, CaseName: null }
            && wanted.Declared is { CaseName: { } one } use && SumTypes.SameDefinition(sum, use.Definition)
                ? (sum.Name, one)
                : null;

        // A value of a known type that the file gives no methods to. Others may give it them later.
        private void Satisfies(Symbol function, string parameter, string protocol, SExprBase argument)
        {
            var known = KnownAs(argument)?.Type ?? Inference.TypeOf(argument)?.Type;
            string[] names = known switch
            {
                NamedType { Name: var name } => ExtendedAs(name),
                DeclaredType { IsRecord: true } record => [record.Name],
                _ => []
            };
            var at = argument.Position.IsKnown ? argument.Position : function.Position;
            if (names is not [var type, ..] || !at.IsKnown
                || Context.Server.Extended(File, Lists, protocol) is not { } extended || names.Any(extended.Contains)) return;
            Add(new Diagnostic("Does not satisfy a protocol")
            {
                Headline = $"`{type}` does not satisfy `{protocol}`",
                Primary = new Label(at, $"nothing here gives {type} the methods of {protocol}"),
                Text = $"{function.Name}: {parameter} takes a value that satisfies {protocol}, and {type} does not",
                Hint = $"Give it them with (extend {type} {protocol} ...)."
            }, at, Error);
        }

        // The names that extend writes for the kinds of value that a type has.
        private static string[] ExtendedAs(string name) => name switch
        {
            "Integer" => ["int", "bigint", "byte"],
            "Int32" or "Int64" => ["int"],
            "String" => ["string"],
            "Double" => ["double"],
            "Decimal" => ["decimal"],
            "Boolean" => ["boolean"],
            "Char" => ["char"],
            "Keyword" => ["keyword"],
            _ => []
        };

        // What makes a function or a value as written, and .NET, whose types are not read here.
        private bool IsUnasked(Symbol head) =>
            Evaluator.Unprefixed(head.Name) is var word && (DefinitionHeads.IsLambda(word)
                || word is "quote" or "quasiquote" or "new" or "expect")
            || head.Name.AsSpan().IndexOfAny('.', ':') >= 0 && Context.Server._crossFile.OriginOf(File, head.Name) is null
               && TypeSource.CalleeOf(head) is null;
    }
}
