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
                if (headIsLocal || isStep || Skipped.Holds(span)) continue;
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
                if (ByStart.TryGetValue(start, out var use) && !use.IsLocal && !Context.IsAssigned(function))
                    JudgeCall(use.Name, call, span);
            }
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

        private void JudgeCall(string name, List written, TextRange span)
        {
            if (Thrown.Holds(span)) return;
            var callee = Context.CalleeOnce(name);
            if (name == "with" && callee is null && !File.Named("with").Any()) CheckCopy(written);
            if (callee is null && Context.RecordCalled(name) is { } record && written.Count - 1 == record.Fields.Count)
            {
                foreach (var (field, argument) in record.Fields.Zip(written.Rest))
                {
                    var declared = new DeclaredParameter(field.Name, field.Type, field.Type.ToString(), Here(record.Name, field.At));
                    if (Unfit(name, declared, argument, written) is { } wrong) Report(wrong);
                    else JudgeContainers(name, declared, argument);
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
                var library = made ?? Context.LibraryOnce(name);
                if (library is null) return;
                foreach (var wrong in Evaluator.UnfitArguments(library, written, KnownAs, TypeSource.IsLanguage, Context.Judgements,
                             builtIn: made is null))
                    Report(wrong);
                if (library.Rules.Count > 0 && Evaluator.BrokenRule(library, written) is { } broken)
                    Emit(broken.Diagnostic, broken.Position, broken.Detail, "argument-rule");
            }
        }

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
                    var declared = new DeclaredParameter(field.Name, field.Type, field.Type.ToString(), Here(record.Name, field.At));
                    if (Unfit(record.Name, declared, call[i + 1], call) is { } wrong) Report(wrong);
                    else JudgeContainers(record.Name, declared, call[i + 1]);
                    continue;
                }

                var diagnostic = Evaluator.UnknownFieldDiagnostic(record.Name, fields, key);
                Emit(diagnostic, key.Position, diagnostic.Primary!.Text!, "unknown-field");
            }
        }
    }
}
