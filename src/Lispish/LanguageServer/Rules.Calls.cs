namespace Lispish.LanguageServer;

// Rules for the arguments of calls.
internal sealed partial class Server
{
    // What the calls of functions, records and the steps of threading forms give them.
    private sealed partial class CallsRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            foreach (var (call, use) in Context.Server.CallSites(File, Text, Syntax, ByStart, Resolver, Opaque))
            {
                // An accessor such as (remove [this handler] ...) is no call of the function by its name.
                if (use.IsLocal || Context.Headers.Contains(call.Start) || Lists.At(call.Start) is not { } written
                    || written.First is Symbol called && Context.IsAssigned(called))
                    continue;
                JudgeCall(use.Name, written, new TextRange(call.Start, call.End));
            }

            foreach (var (form, headIsLocal, isStep, span) in Judged)
            {
                if (isStep || Skipped.Holds(span)) continue;
                if (form.First is Symbol called) JudgeHeld(called, form, span);
                if (headIsLocal) continue;
                if (form is { Count: > 2, First: Symbol thread } && IsThread(thread.Name)
                    && TypeSource.IsLanguage(thread))
                    JudgeSteps(form);
                else
                    JudgeRequest(form, span);
            }
        }

        private void JudgeSteps(List form)
        {
            foreach (var (head, call, _) in Steps(form))
            {
                if (head is not Symbol { Position.IsKnown: true } function) continue;
                var start = Index.Offset(function.Position);
                var span = new TextRange(start, start + function.Name.Length);
                JudgeRequest(call, span);
                JudgeHeld(function, call, span);
                if (ByStart.TryGetValue(start, out var use) && !use.IsLocal && !Context.IsAssigned(function))
                    JudgeCall(use.Name, call, span);
            }
        }

        // A call of a name declared as a fn type, which the run checks against that type.
        private void JudgeHeld(Symbol head, List call, TextRange span)
        {
            if (!head.Position.IsKnown || Thrown.Holds(span) || TypeSource.CalleeOf(head) is not null
                || Context.Inference.HeldAs(head) is not { } type)
                return;
            var arguments = call.Rest.ToArray();
            var at = Context.DeclaredAs(head)?.At ?? default;
            var (least, most) = Evaluator.HeldCounts(type);
            if (arguments.Length < least || arguments.Length > most)
            {
                var wanted = Evaluator.CountOfArguments(Evaluator.ArgumentRange(least, most));
                var message = $"{head.Name} takes {wanted}, but is called with {arguments.Length}";
                Emit(new Diagnostic("Wrong number of arguments")
                {
                    Primary = new Label(head.Position, $"{Evaluator.Arguments(arguments.Length)} given"),
                    Secondary = at.IsKnown ? [new Label(at, $"{head.Name} is declared here")] : [],
                    Text = message,
                    Hint = $"Call {head.Name} with {wanted}, or change its declared type."
                }, head.Position, message, "arity");
                return;
            }

            foreach (var (place, wanted, argument) in Evaluator.HeldArguments(type, arguments))
                if (KeptType.Asks(wanted))
                    Judge(head.Name, new DeclaredParameter(place, wanted, wanted.ToString(), at),
                        argument, call, converts: true);
        }

        // A request or a message that no clause takes crashes the server.
        private void JudgeRequest(List call, TextRange span)
        {
            if (Thrown.Holds(span)) return;
            if ((Inference.CalledServer(call) ?? Inference.ToldServer(call)) is not var (server, clauses) || clauses.Count > 0)
                return;
            var kind = ((Symbol)call.First).Name;
            var request = call[2];
            var at = request.Position.IsKnown ? request.Position : call.First.Position;
            if (!at.IsKnown) return;
            var problem = $"{server.Name} has no {kind} clause that takes {request.ToSyntax()}";
            var taken = server.Clauses(kind).Select(c => c.Pattern.ToSyntax()).ToList();
            var patterns = string.Join(" ", taken);
            var near = Suggest.DidYouMean(Suggest.Similar(request.ToSyntax(), taken)) is { } meant ? $"{meant} " : "";
            Emit(new Diagnostic("No clause fits")
            {
                Primary = new Label(at, $"{server.Name} has no {kind} clause for this"),
                Text = $"{kind}: {problem}",
                Hint = patterns.Length == 0
                    ? $"Add a {kind} clause to {server.Name}, such as ({kind} {request.ToSyntax()} state "
                      + (kind == "call" ? "(reply value state))." : "(noreply state)).")
                    : $"{near}The {kind} clauses take {patterns}. Send one of those, or add a clause to {server.Name} for this one."
            }, at, $"{kind}: {problem}", "wrong-type");
        }

        // (new Animal) is exactly an Animal, so it is wrong where a class that derives from Animal is wanted.
        private void JudgeClasses(string name, ClosureValue closure, List written)
        {
            if (closure.Types is not { } types) return;
            foreach (var (place, argument) in Evaluator.Placed(closure, written))
                if (types.Each[place] is { } declared && Context.NeverMade(declared, argument) is { } made)
                    Report(Evaluator.WrongClass(name, declared, made, argument));
        }

        private void JudgeCall(string name, List written, TextRange span)
        {
            if (Thrown.Holds(span)) return;
            var callee = Context.CalleeOnce(name);
            if (name == "with" && callee is null && !File.Named("with").Any()) CheckCopy(written);
            if (callee is null && Context.RecordCalled(name) is { } record && written.Count - 1 == record.Fields.Count)
            {
                foreach (var (field, argument) in record.Fields.Zip(written.Rest))
                {
                    var declared = new DeclaredParameter(field.Name, field.Type, field.Type.ToString(), Here(record.Name, field.At)) { Admission = field.Admission };
                    Judge(name, declared, argument, written, converts: true);
                }
            }
            else if (callee is var (closure, macro))
            {
                // A macro is given a name as it is written, not what it stands for.
                foreach (var wrong in Evaluator.UnfitArguments(closure, written, macro ? _ => null : KnownAs,
                         TypeSource.IsLanguage, Context.Judgements))
                    Report(wrong);
                if (!macro)
                {
                    JudgeArities(closure, written);
                    JudgeClasses(name, closure, written);
                    if (closure.Types is { } types)
                        foreach (var (place, argument) in Evaluator.Placed(closure, written))
                            if (types.Each[place] is { } declared)
                                JudgeContainers(name, declared, argument);
                }
                if (closure.Rules is { } rules && Evaluator.BrokenRule(
                        CallSignature.Of(closure.Name ?? name, closure.Written()) with { Rules = rules }, written) is { } broken)
                    Emit(broken.Diagnostic, broken.Position, broken.Detail, "argument-rule");
            }
            else if (!Skipped.Holds(span))
            {
                var made = Context.Made(name);
                if (made is null && written.First is Symbol head && TypeSource.IsLanguage(head))
                {
                    JudgeArray(head.Name, written);
                    JudgeKinds(head.Name, written);
                    JudgeDecimals(head.Name, written);
                    JudgeNewRecord(head.Name, written);
                }
                var library = made ?? Context.LibraryOnce(name);
                if (library is null) return;
                foreach (var wrong in Evaluator.UnfitArguments(library, written, KnownAs, TypeSource.IsLanguage, Context.Judgements,
                             builtIn: made is null))
                    Report(wrong);
                if (library.Rules.Count > 0 && Evaluator.BrokenRule(library, written) is { } broken)
                    Emit(broken.Diagnostic, broken.Position, broken.Detail, "argument-rule");
            }
        }

        // new makes a .NET object, which a record of the program's is not.
        private void JudgeNewRecord(string word, List call)
        {
            if (word != "new" || call.Count < 2 || call[1] is not Symbol { Position.IsKnown: true } made
                || Context.RecordCalled(made.Name) is null || DotNet.TryFindType(made.Name, out _))
                return;
            var message = $"new: {made.Name} is a record, not a .NET type";
            Emit(new Diagnostic("Record made with new")
            {
                Primary = new Label(made.Position, $"{made.Name} is a record"),
                Text = message,
                Hint = $"Leave out new, as in ({made.Name} ...)."
            }, made.Position, message, "unknown-type");
        }

        // .NET arrays are of a fixed size, and = compares them with nothing but another array or nil.
        private void JudgeArray(string name, List call)
        {
            if (name == "conj")
            {
                if (call.Count >= 2 && ArrayType(call[1]) is { } array)
                    ReportArray(call[1], array, "Type mismatch", $"conj can't add to {call[1].ToSyntax()}, which is an array",
                        "an array can't be added to");
            }
            else if (IsEquality(name))
            {
                var arrays = call.Rest.Select(ArrayType).ToList();
                foreach (var (left, right) in ComparedPairs(name, call.Count))
                {
                    var (at, other) = arrays[left - 1] is not null ? (left, right) : (right, left);
                    if (arrays[at - 1] is not { } array || KindOther(call[other]) is not { } kind) continue;
                    ReportArray(call[at], array, Evaluator.DifferentKindsTitle,
                        $"{name} can't compare the array {call[at].ToSyntax()} with a {kind}", $"this is an {array}",
                        offersCopy: kind is "Vector" or "List" or "LazySeq");
                    return;
                }
            }
        }

        private static bool IsEquality(string name) => name is "=" or "/=" or "!=" or "not=";

        // /= asks that all differ, so it compares every two. The others compare each argument with the next.
        private static IEnumerable<(int Left, int Right)> ComparedPairs(string name, int count) =>
            from right in Enumerable.Range(2, Math.Max(0, count - 2))
            from left in Enumerable.Range(1, right - 1)
            where name == "/=" || left == right - 1
            select (left, right);

        private TypeExpr? ArrayType(SExprBase given) =>
            KnownAs(given)?.Type is { } type && TypeSubstitution.WithoutNil(type) is NamedType { Name: "Array" } array
                ? array
                : null;

        // The kind of a value that = refuses to compare with an array, or null where it may not.
        private string? KindOther(SExprBase given) => given is KeywordValue
            ? "Keyword"
            : KnownAs(given)?.Type is NamedType { Name: "Vector" or "List" or "LazySeq" or "Set" or "Map" or "String" or "Integer" or "Keyword" } known
                ? known.Name
                : null;

        private void ReportArray(SExprBase at, TypeExpr array, string title, string message, string label, bool offersCopy = true)
        {
            var position = at.Position;
            if (!position.IsKnown) return;
            var copy = $"(vec {at.ToSyntax()})";
            Emit(new Diagnostic(title)
            {
                Primary = new Label(position, label),
                Text = $"{message}. Its type is {array}.",
                Hint = offersCopy ? $"Make a vector of its items, with {copy}." : Evaluator.DifferentKindsHint,
                Fixes = offersCopy && at is Symbol && Fix.Replace(position, copy, null, Confidence.Suggestion) is { } fix ? [fix] : []
            }, position, message, "wrong-type");
        }

        // = compares two values only where they are of one kind, or one of them is nil.
        private void JudgeKinds(string name, List call)
        {
            if (!IsEquality(name)) return;
            foreach (var (left, right) in ComparedPairs(name, call.Count))
            {
                if (KindsOf(call[left]) is not var (first, firstKinds) || KindsOf(call[right]) is not var (second, secondKinds))
                    continue;
                if ((UnknownMember(first, call[right], name) ?? UnknownMember(second, call[left], name)) is { } unknown)
                {
                    Report(unknown);
                    return;
                }

                if (firstKinds.Overlaps(secondKinds)) continue;
                var position = call[right].Position.IsKnown ? call[right].Position : call.First!.Position;
                if (!position.IsKnown) return;
                var (one, other) = (Inference.Article(Unify.Show(first)), Inference.Article(Unify.Show(second)));
                var message = $"{name} can't compare {Blame.ShownWithin(call[left], 60)}, {one}, with "
                              + $"{Blame.ShownWithin(call[right], 60)}, {other}";
                Emit(new Diagnostic(Evaluator.DifferentKindsTitle)
                {
                    Primary = new Label(position, $"this is {other}"),
                    Text = $"{message}.",
                    Hint = Evaluator.DifferentKindsHint
                }, position, message, "wrong-type");
                return;
            }
        }

        // No comparison mixes a Decimal with a floating point number.
        private void JudgeDecimals(string name, List call)
        {
            var equality = IsEquality(name);
            var pairs = name switch
            {
                "<" or "<=" or ">" or ">=" => ComparedPairs(name, call.Count),
                _ when equality => ComparedPairs(name, call.Count),
                // What max and min compare after the first two depends on the values.
                "max" or "min" when call.Count == 3 => ComparedPairs("<", call.Count),
                _ => []
            };
            foreach (var (left, right) in pairs)
            {
                var first = NumberName(call[left]);
                if (first is not ("Decimal" or "Double" or "Single")) continue;
                var second = NumberName(call[right]);
                var decimalAt = first == "Decimal" && second is "Double" or "Single" ? left
                    : second == "Decimal" && first is "Double" or "Single" ? right
                    : 0;
                if (decimalAt == 0) continue;
                var position = call[right].Position.IsKnown ? call[right].Position : call.First!.Position;
                if (!position.IsKnown) return;
                var other = call[decimalAt == left ? right : left];
                var message = $"{name} can't compare {Blame.ShownWithin(call[left], 60)}, a {first}, with "
                              + $"{Blame.ShownWithin(call[right], 60)}, a {second}";
                Emit(new Diagnostic(equality ? Evaluator.DifferentKindsTitle : "Values that cannot be compared")
                {
                    Primary = new Label(position, $"this is a {second}"),
                    Secondary = call[left].Position.IsKnown ? [new Label(call[left].Position, $"this is a {first}")] : [],
                    Text = $"{message}.",
                    Hint = "Convert one first, with (double x) or (decimal x).",
                    Fixes = Conversions((call[decimalAt], "double"), (other, "decimal"))
                }, position, message, "wrong-type");
                return;
            }
        }

        private static System.Collections.Generic.List<Fix> Conversions(params (SExprBase Value, string To)[] offered) =>
        [
            .. offered
                .Where(o => o.Value is Symbol && o.Value.Position.IsKnown)
                .Select(o => Fix.Replace(o.Value.Position, $"({o.To} {o.Value.ToSyntax()})", null, Confidence.Suggestion))
                .OfType<Fix>()
        ];

        private string? NumberName(SExprBase given) =>
            KnownAs(given)?.Type is NamedType { Arguments.Count: 0, Name: var name }
                ? name
                : null;

        // = takes a keyword or a set for a value of an enum, and stops at one that stands for none.
        private static EvalException? UnknownMember(TypeExpr type, SExprBase written, string name) =>
            written is KeywordValue or SetValue && Evaluator.EnumOf(type) is { } found
                ? Evaluator.UnknownToEnum(found, written, name)
                : null;

        // The type of a value with the kinds that = tells apart in it, or null where it may be compared with anything.
        private (TypeExpr Type, HashSet<string> Kinds)? KindsOf(SExprBase given)
        {
            var inferred = Inference.TypeOf(given);
            if ((KnownAs(given)?.Type ?? inferred?.Type) is not { } type) return null;
            var held = inferred?.DotNetHeld == true;
            var kinds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var choice in type is UnionType union ? union.Choices : [type])
            {
                if (Evaluator.EnumOf(choice) is not null)
                {
                    // Which = takes a keyword or a set for.
                    kinds.UnionWith([".NET", "Keyword", "Set"]);
                    continue;
                }

                if (KindOf(choice, held) is not { } kind) return null;
                kinds.Add(kind);
            }

            return (type, kinds);
        }

        // Arrays are judged apart, and nil is compared with anything.
        private static string? KindOf(TypeExpr type, bool heldByDotNet) => type switch
        {
            BoundedType bounded => KindOf(bounded.Type, heldByDotNet),
            WhereType where => KindOf(where.Type, heldByDotNet),
            TupleType => "sequence",
            DeclaredType { IsRecord: true } record => $"record {record.Name}",
            NamedType { Name: var name } when Unify.IsNumber(name) => "number",
            NamedType { Name: "Vector" or "List" or "LazySeq" } => "sequence",
            NamedType { Name: "String" or "Char" or "Keyword" or "Boolean" or "Symbol" or "Set" or "Map" } named => named.Name,
            // A .NET method's sequence is an object of .NET's, and any other may be a sequence of Lispish's.
            NamedType { Name: var name } when heldByDotNet && (name == "Seq" || name.Contains('.')) => ".NET",
            _ => null
        };

        // A function given where one that is called with another number of arguments is declared.
        private void JudgeArities(ClosureValue closure, List call)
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
        private IEnumerable<SExprBase>? ParametersOf(SExprBase given)
        {
            if (given is List { Count: >= 3, First: Symbol { Name: "fn" or "lambda" } } lambda)
                return BindingList.Items(lambda[1]);
            if (given is not Symbol { Position.IsKnown: true } name
                || !ByStart.TryGetValue(Index.Offset(name.Position), out var use) || use.IsLocal || Context.IsAssigned(name)
                || File.Named(use.Name).Where(d => d.SymbolKind != 6).Take(2).ToList() is not [{ Broken: false } definition]
                || Lists.At(definition.Start) is not { Count: > 2, First: Symbol head } form)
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

        // A place in another file would be taken for the same line and column of this one.
        private SourcePosition Here(string record, SourcePosition at) => File.Named(record).Any() ? at : default;

        // The fields that with is given and their values, where the record that is copied is certain.
        private void CheckCopy(List call)
        {
            // A function of the file that has a record's name is what is called, not the record.
            if (call.Count < 3
                || call[1] is List { IsEmpty: false, First: Symbol made }
                    && File.Named(made.Name).Any(d => d.Form is not ("defrecord" or "defunion"))
                || KnownAs(call[1])?.Type is not DeclaredType { IsRecord: true } record)
                return;
            var fields = record.Fields.Select(f => f.Name).ToList();
            for (var i = 2; i < call.Count; i += 2)
            {
                if (call[i] is not KeywordValue { Position.IsKnown: true } key) continue;
                if (fields.IndexOf(key.Name) is >= 0 and var at)
                {
                    var field = record.Fields[at];
                    if (i + 1 >= call.Count) continue;
                    var declared = new DeclaredParameter(field.Name, field.Type, field.Type.ToString(), Here(record.Name, field.At)) { Admission = field.Admission };
                    Judge(record.Name, declared, call[i + 1], call, converts: true);
                    continue;
                }

                var diagnostic = Evaluator.UnknownFieldDiagnostic(record.Name, fields, key);
                Emit(diagnostic, key.Position, diagnostic.Primary!.Text!, "unknown-field");
            }
        }
    }
}
