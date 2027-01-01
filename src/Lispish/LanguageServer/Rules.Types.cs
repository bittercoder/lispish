namespace Lispish.LanguageServer;

// Rules for written types and for what inference reports.
internal sealed partial class Server
{
    // Computed types and intersections wherever one is written.
    private sealed class WrittenTypesRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            // Most texts have neither, which spares reading each type again.
            var computes = ComputedTypes.Operators.Append(MatchType.Word).Any(word => Text.Contains(word, StringComparison.Ordinal));
            var intersects = Text.Contains("(and", StringComparison.Ordinal);
            foreach (var node in computes || intersects ? TypePlace.Written(Text, Syntax.Top) : [])
            {
                if (Opaque.Holds(new TextRange(node.Start, node.End)) || Thrown.Holds(new TextRange(node.Start, node.End))
                    || !computes && !Text.AsSpan(node.Start, node.End - node.Start).Contains("(and", StringComparison.Ordinal)
                    || HalfWritten.Forms(Text, node.Start, node.End) is not [var code])
                    continue;
                var computed = ComputedTypes.IsIn(code);
                if (computed || intersects) Judge(code, computed);
            }

            // The types that are written elsewhere than after :type and :returns, of which only an intersection that nothing
            // can be is said here, as it fails wherever it is read.
            foreach (var (form, headIsLocal, _, span) in intersects ? Judged : [])
            {
                if (headIsLocal || Skipped.Holds(span) || Thrown.Holds(span) || form.First is not Symbol head) continue;
                var written = head.Name switch
                {
                    "expect" or "matches?" or "explain" when form.Count == 3 => [form[1]],
                    "fits?" when form.Count == 3 => [form[1], form[2]],
                    "defunion" => form.Skip(2).OfType<List>().SelectMany(c => c.Skip(1)).OfType<List>()
                        .Where(TypeSyntax.IsAnnotated).Select(field => TypeSyntax.Split(field).Type),
                    _ => Enumerable.Empty<SExprBase>()
                };
                if (!TypeSource.IsLanguage(head)) continue;
                foreach (var type in written) Judge(type, computed: false);
            }
        }

        // Reads a written type for what is wrong with it that reading it in passing does not say: an intersection that
        // nothing can be, and anything at all with a computed type.
        private void Judge(SExprBase written, bool computed)
        {
            try
            {
                TypeSyntax.Read(written, Context.Named(File, Lists, quiet: !computed));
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
    }

    // A cast, an as or a pattern of a match or a catch that names no type, and a pattern that match or catch has none of
    // the shape of. Each fails when it runs.
    private sealed class NamedTypesRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            foreach (var (form, headIsLocal, isStep, span) in Judged)
                if (!headIsLocal && !isStep && !Skipped.Holds(span) && !Thrown.Holds(span)
                    && form.First is Symbol { Name: "match" } match && TypeSource.IsLanguage(match))
                    foreach (var clause in Inference.MatchClauses(form))
                        if (clause.Pattern is not KeywordValue)
                            Pattern(clause.Pattern, span);

            foreach (var (form, headIsLocal, isStep, span) in Judged)
                if (!headIsLocal && !isStep && !Skipped.Holds(span) && !Thrown.Holds(span)
                    && form.First is Symbol { Name: "try" } attempt && TypeSource.IsLanguage(attempt))
                    foreach (var clause in form.Rest.OfType<List>())
                        // A clause with no name for what is caught is reported by the form's own check.
                        if (clause is { Count: >= 3, First: Symbol { Name: "catch" } }
                            && clause[2] is Symbol { Package: null })
                            CatchPattern(clause[1], span);

            foreach (var (form, headIsLocal, _, span) in Judged)
                if (!headIsLocal && form is { Count: 3, First: Symbol { Name: "cast" or "as" } conversion, Rest.First: Symbol { Package: null, Position.IsKnown: true } type }
                    && !Skipped.Holds(span) && !Thrown.Holds(span) && TypeSource.IsLanguage(conversion)
                    && NoSuchType(type.Name, span))
                    Emit(DotNet.UnknownType(type.Name, type.Position).Diagnostic, type.Position, $"unknown type {type.Name}", "unknown-type");
        }

        private void CatchPattern(SExprBase pattern, TextRange at)
        {
            var unknown = false;
            try
            {
                TryForm.CheckExceptionPattern(pattern, symbol =>
                {
                    if (DotNet.TryFindType(symbol.Name, out var type)
                        || (type = BuiltInType.Converted(symbol.Name)) is not null)
                        // The program's own exception types are not there before it runs, and may be named like .NET's.
                        return Context.Server._workspace.Files.Any(f => f.Named(symbol.Name).Any()) ? null : type;
                    // A name in lower case is most likely a variable, and is reported as one that is not defined.
                    if (symbol.Position.IsKnown && char.IsUpper(symbol.Name[0]) && NoSuchType(symbol.Name, at))
                    {
                        unknown = true;
                        Emit(DotNet.UnknownType(symbol.Name, symbol.Position).Diagnostic, symbol.Position,
                            $"unknown type {symbol.Name}", "unknown-type");
                    }

                    return null;
                }, properties: true);
            }
            catch (EvalException error) when (!unknown && error.Position.IsKnown)
            {
                Emit(error.Diagnostic, error.Position, error.Detail, "bad-form");
            }
        }

        // A name with a dot may be of an assembly that is not loaded here.
        private bool NoSuchType(string name, TextRange at) =>
            name.IndexOfAny(['.', '/']) < 0 && !DotNet.TryFindType(name, out _) && BuiltInType.Converted(name) is null
            && (TypeNames.TrySplitGeneric(name, out var definition, out var arguments)
                ? arguments.Any(a => NoSuchType(a, at)) || Unheard(definition, at)
                : Unheard(name, at));

        private bool Unheard(string name, TextRange at) =>
            Context.Names.Complete && !Context.Names.Known.Contains(name) && TypeAliases.Open(name) is null
            // What a loaded file imports is not followed.
            && !File.Requires.Any(r => r.IsLoad)
            && !Evaluator.IsAliasWithoutRunning(name, Context.Server.Session)
            && Context.Server.Session?.TryLookup(name, out _) != true
            && !Context.Server._workspace.Files.Any(f => f.Definitions.Any(d => d.Name == name))
            && !IsTypeVariable(name, at);

        private void Pattern(SExprBase pattern, TextRange at)
        {
            if (pattern is VectorValue vector)
            {
                Patterns(BindingList.Items(vector)!.Where(p => p is not Symbol), at);
                return;
            }

            if (pattern is not List { IsEmpty: false } list) return;
            var parts = list.Rest.ToArray();
            switch (list.First)
            {
                case KeywordValue:
                    Refuse(list);
                    return;
                // What follows these is a value, not a pattern.
                case Symbol { Name: "quote" or "==" or "%empty" }:
                    return;
                case Symbol { Name: "or" or "and" or "not" or "list" or "cons" or "%cons" }:
                    Patterns(parts, at);
                    return;
                case Symbol { Name: "?" }:
                    Patterns(parts.Skip(1), at);
                    return;
                case Symbol { Name: "app" } when parts.Length == 2:
                    Pattern(parts[1], at);
                    return;
                case Symbol { Name: "dict" }:
                    Patterns(parts.Where((_, i) => i % 2 == 1), at);
                    return;
                case Symbol { Name: "number" or "integer" }:
                    Patterns(parts, at);
                    return;
                case Symbol { Package: null, Position.IsKnown: true } type:
                    // What has & in it is said to be wrong by what reads a list pattern.
                    if (Context.Names.Known.Contains(type.Name) || parts.Any(p => p is Symbol { Name: "&" })) return;
                    var builtIn = BuiltInType.Named(type.Name) is not null;
                    var unknown = !builtIn && NoSuchType(type.Name, at);
                    if (!unknown && !builtIn) return;
                    if (PatternRefusal.Of(list) is not null) Refuse(list);
                    else if (unknown)
                        Emit(DotNet.UnknownType(type.Name, type.Position).Diagnostic, type.Position,
                            $"unknown type {type.Name}", "unknown-type");
                    return;
                case StringValue or IntValue:
                    Refuse(list);
                    return;
            }
        }

        private void Patterns(IEnumerable<SExprBase> patterns, TextRange at)
        {
            foreach (var pattern in patterns) Pattern(pattern, at);
        }

        private void Refuse(List pattern)
        {
            if (!pattern.Position.IsKnown || PatternRefusal.Of(pattern) is not var (label, said, hint)) return;
            // A run names the form that it is in, where the message does not.
            var message = said.StartsWith("match: ", StringComparison.Ordinal) ? said : $"match: {said}";
            Emit(new Diagnostic("Unknown pattern")
                {
                    Primary = new Label(pattern.Position, label),
                    Text = message,
                    Hint = hint
                }, pattern.Position, message, "bad-form");
        }

        // A class or a method may have type variables of its own, which .NET knows when it runs.
        private bool IsTypeVariable(string name, TextRange at)
        {
            bool Declares(SExprBase code) => code is List { IsEmpty: false } list
                && (list.First is not Symbol { Name: "cast" or "as" }
                    && list.Take(2).OfType<Symbol>().Any(s => GenericName.Split(s.Name).Variables.Contains(name))
                    || list.Any(Declares));

            return Forms(Text, Syntax.Top, MemberForms.Contains)
                .Any(m => m.Start <= at.Start && at.End <= m.End && Lists.At(m.Start) is { } form && Declares(form));
        }
    }

    // What is wrong in a frame, a call of .NET and between the types that go through a call.
    private sealed class WorkedTypesRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            CheckFrames();
            CheckDotNet();
            CheckThrough();
        }

        // A verb of frames reads keywords as columns, so nothing else checks what is written in it.
        private void CheckFrames()
        {
            foreach (var (form, headIsLocal, isStep, _) in Judged)
                if (!headIsLocal && !isStep && form.First is Symbol verb && TypeSource.FrameVerb(verb) is not null)
                    Inference.TypeOf(form);
        }

        private void CheckDotNet()
        {
            foreach (var (form, headIsLocal, isStep, span) in Judged)
                if (!headIsLocal && !isStep && !Skipped.Holds(span) && !Thrown.Holds(span)
                    && TypeSource.DotNetCall(form) is var (member, taken))
                    foreach (var wrong in Evaluator.UnfitArguments(member, taken, KnownAs, TypeSource.IsLanguage, Context.Judgements))
                        Report(wrong);
        }

        // What is wrong between the types that go through a call is found as its own type is worked out.
        private void CheckThrough()
        {
            foreach (var (form, headIsLocal, isStep, span) in Judged)
                if (!headIsLocal && !isStep && !Skipped.Holds(span) && !Thrown.Holds(span)
                    // (:base ...) calls the base class's constructor, and reads no key.
                    && !Context.BaseCalls.Contains(form))
                    Inference.TypeOf(form);
        }
    }

    // A clause that is not at the start says nothing, so it is said wherever it is.
    private sealed class LanguageClauseRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            foreach (var (form, headIsLocal, _, span) in Judged)
                if (!headIsLocal && form.First is Symbol head && Evaluator.Unprefixed(head.Name) == "language"
                    && TypeSource.IsLanguage(head)
                    && LanguageClause.Misplaced(form, Text, span.Start) is { } wrong)
                    Emit(wrong.Diagnostic, wrong.Position, wrong.Detail, "bad-form");
        }
    }

    private sealed class MatchesRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            foreach (var (form, headIsLocal, isStep, span) in Judged)
                if (!headIsLocal && !isStep && !Skipped.Holds(span) && !Thrown.Holds(span)
                    && form.First is Symbol { Name: "match" } match && TypeSource.IsLanguage(match))
                    Context.Server.MatchRules(new MatchForm(Text, Index, form, Context.Records(), KnownAs(form[1])?.Type,
                        Context.ParameterDeclared(form[1]),
                        protocol => Context.Server.Extended(File, Lists, protocol), Policy), Findings, Seen);
        }
    }
}
