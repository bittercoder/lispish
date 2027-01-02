namespace Lispish.LanguageServer;

// The first reading of a file: what each definition declares, and what is wrong with it by itself.
internal sealed partial class Server
{
    private sealed partial class CheckContext
    {
        // Judged once every name is bound.
        public System.Collections.Generic.List<(ClosureValue Closure, List Form, SExprBase Last)> WrittenResults { get; } = [];

        // The last forms of async functions, which must not be tasks that :returns refuses.
        public System.Collections.Generic.List<(ClosureValue Closure, SExprBase Last)> AsyncResults { get; } = [];

        // Those that give a type variable, of which a case of a match may say what it is.
        public System.Collections.Generic.List<(ClosureValue Closure, List Form, List Last)> VariableResults { get; } = [];
        // Those that return a type variable, which only a value of it can be.
        public System.Collections.Generic.List<(ClosureValue Closure, SExprBase Last)> GenericResults { get; } = [];

        // Those of a def whose value is not written out.
        public System.Collections.Generic.List<(Symbol Name, List Form)> ValueDefinitions { get; } = [];

        // A method is chosen by these, so its parameters hold them.
        private void DeclareSpecialised(IEnumerable<SExprBase> parameters)
        {
            foreach (var parameter in parameters)
            {
                if (parameter is not List { Count: 2, First: Symbol { Position.IsKnown: true } name } pair
                    || pair[1] is not Symbol type)
                    continue;
                var written = Evaluator.Specialised(type);
                var (meant, position) = Read(written, Named(file, lists, quiet: true));
                if (meant.Equals(TypeExpr.Any)) continue;
                var at = _index.Offset(name.Position);
                _declaredAt[at] = new DeclaredParameter(name.Name, meant, Unify.Show(meant), position);
                _parametersAt[at] = meant;
            }
        }

        private void NoteWritten(Symbol? parameter, SExprBase type)
        {
            if (parameter is { Position.IsKnown: true } && type is Symbol written)
                _writtenAt[_index.Offset(parameter.Position)] = written.Name;
        }

        private void ReportMissingConversions()
        {
            if (!text.Contains(":accepts", StringComparison.Ordinal) || Server.FormsOf(lists) is not { } forms) return;
            // A conversion that load or a macro declares is not in the text to be found.
            if (forms.Any(f => MayDeclareConversions(f, top: true))) return;
            var (own, given) = (TextTypes.OwnTypes(text), TextTypes.NamesGiven(text));
            foreach (var missing in forms.SelectMany(f =>
                         Evaluator.MissingConversions(f, judgements.Conversions, own, given)))
                Report(missing);
        }

        private static bool MayDeclareConversions(SExprBase code, bool top) =>
            code is List { IsEmpty: false } list
            && (list.First is Symbol { Name: "load" } || !top && list.First is Symbol { Name: "defconversion" }
                || list.Any(part => MayDeclareConversions(part, top: false)));

        // Each definition of the document, for the names of its types and its defaults.
        private void ReadDefinitions(IReadOnlyList<SymbolResolver.Call> calls)
        {
            ReportMissingConversions();
            foreach (var (written, _, _, _) in calls)
            {
                if (!written.Position.IsKnown) continue;
                var start = _index.Offset(written.Position);
                var range = new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
                if (opaque.Holds(range) || lists.At(start) is not { } form) continue;
                form = MetaClause.TakeDef(form).Left;

                if (form is { Count: 3, First: Symbol { Name: "def" } } && form[1] is List annotated
                    && TypeSyntax.IsAnnotated(annotated) && annotated[annotated.Count - 2] is KeywordValue
                    && TypeSyntax.Split(annotated) is (Symbol name, var type))
                {
                    if (Evaluator.UnfitDefinition(name, type, form[2], Named(file, lists, unknown: true), ConstraintNamed, judgements.Conversions) is { } wrong)
                        Report(wrong);
                    // A value that is not written out is judged by what it is known to be.
                    else if (!TypeSyntax.IsLiteral(form[2]) && form[2] is Symbol or List)
                        ValueDefinitions.Add((name, form));
                    if (resolver.Resolve(_index.Offset(name.Position)) is not null
                        && Evaluator.ReadWithoutRunning(name.Name, BindingList.Build([annotated], default),
                            Named(file, lists), constraints: ConstraintNamed) is { Types.Each: [{ } defined] })
                        _declaredAt[_index.Offset(name.Position)] = defined;
                    continue;
                }

                // Read only for how its fields' types are written; the form's own check says what is wrong with it.
                if (form is { Count: >= 3, First: Symbol { Name: "defrecord" } })
                    foreach (var field in form.Skip(2).OfType<VectorValue>().SelectMany(v => BindingList.Items(v)!)
                                 .OfType<List>().Where(TypeSyntax.IsAnnotated))
                    {
                        try
                        {
                            TypeSyntax.Read(TypeSyntax.Split(field).Type, Named(file, lists, unknown: true));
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

                if (form is { Count: >= 4, First: Symbol { Name: "defmethod" } } && BindingList.Items(form[2]) is { } specialised)
                    DeclareSpecialised(specialised);

                // The parameters of a server's init are those of a function.
                if (form is { First: Symbol { Name: "defserver" } }
                    && form.Skip(2).OfType<List>().FirstOrDefault(c => c is { Count: > 1, First: Symbol { Name: "init" } })
                        is { } init
                    && Function(file, lists, BindingList.Build([new Symbol("fn"), .. init.Skip(1)], init.Position), unknown: true)
                        is var (started, typed))
                {
                    DeclareTyped(started, typed);
                    foreach (var wrong in Evaluator.UnfitDefaults(started)) Report(wrong);
                }

                if (form is { Count: >= 2, First: Symbol { Name: "defserver" } } && form[1] is Symbol served)
                    DeclareReplies(served.Name, form);

                if (Function(file, lists, form, unknown: true) is not var (closure, parameters)) continue;
                // A macro's body is what makes the code, not what a call of it gives.
                if (form.First is Symbol { Name: var definer } && Evaluator.Unprefixed(definer) != "defmacro"
                    && Evaluator.UnfitResult(closure, form.Last(), judgements.Conversions) is { } result)
                    Report(result);
                foreach (var wrong in Evaluator.UnfitDefaults(closure)) Report(wrong);
                var body = form is { Count: 3 } && form[2] is List lambda && form.First is Symbol { Name: var def }
                    && DefinitionHeads.IsDefine(Evaluator.Unprefixed(def)) && form[1] is Symbol ? lambda : form;
                var isMacro = body.First is Symbol { Name: var macro } && Evaluator.Unprefixed(macro) == "defmacro";
                if (!isMacro && closure is { Returns: { Type: not MatchType } returns }
                    && !Unify.HasVariables(returns.Type))
                {
                    if (closure.IsAsync) AsyncResults.Add((closure, body.Last()));
                    if (body.Last() is (Symbol or List or VectorValue or SetValue or MapValue) and var last)
                        WrittenResults.Add((closure, body, last));
                }
                if (closure is { Returns.Type: TypeVariable }
                    && !(body.First is Symbol { Name: var maker } && Evaluator.Unprefixed(maker) == "defmacro"))
                    GenericResults.Add((closure, body.Last()));
                if (closure is { Returns.Type: TypeVariable } && body.Last() is List branching)
                    VariableResults.Add((closure, body, branching));
                DeclareTyped(closure, parameters);
            }
        }

        // What a clause is written to reply with is judged against what it says it replies with.
        private void DeclareReplies(string server, List form)
        {
            var named = Named(file, lists, unknown: true);
            foreach (var clause in ReplyClause.In(form, named, ConstraintNamed))
            {
                if (clause.Replies is not { } replies) continue;
                var written = clause.TypeWritten!;
                var declared = new DeclaredParameter(Evaluator.TheResult, replies, TypeSyntax.Written(written, replies),
                    written.Position);
                var closure = new ClosureValue($"{server}'s reply", [], [], new Environment()) { Returns = declared };
                foreach (var value in clause.Body.SelectMany(ReplyClause.Replied))
                    if (TypeSyntax.IsLiteral(value) && Evaluator.UnfitResult(closure, value, judgements.Conversions) is { } wrong) Report(wrong);
                    else if (value is Symbol or List or VectorValue or SetValue or MapValue)
                        WrittenResults.Add((closure, clause.Written, value));
            }
        }

        private void DeclareTyped(ClosureValue closure, List parameters)
        {
            var defaulted = false;
            foreach (var item in parameters)
            {
                defaulted |= item is Symbol { Name: "&optional" or "&key" };
                if (item is not List parameter || !Evaluator.IsAnnotated(parameter, defaulted)) continue;
                var (bare, written) = TypeSyntax.Split(parameter);
                if ((bare is List { IsEmpty: false } pair ? pair.First : bare) is not Symbol { Position.IsKnown: true } symbol)
                    continue;
                var at = closure.Parameters.IndexOf(symbol.Name);
                // Within the body the rest parameter is a sequence, and its type is that of each item.
                if (closure.IsVariadic && at == closure.Required + closure.OptionalCount) continue;
                NoteWritten(symbol, written);
                if (at < 0 || closure.Types?.Each[at] is not { } declared) continue;
                _declaredAt[_index.Offset(symbol.Position)] = declared;
                _parametersAt[_index.Offset(symbol.Position)] = declared.Type;
            }
        }
    }
}
