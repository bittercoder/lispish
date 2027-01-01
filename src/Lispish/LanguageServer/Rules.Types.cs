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

    // A cast or an as that names no type, which fails when it runs.
    private sealed class CastTypesRule(CheckContext context) : CheckRule(context)
    {
        public override void Run()
        {
            foreach (var (form, headIsLocal, _, span) in Judged)
                if (!headIsLocal && form is { Count: 3, First: Symbol { Name: "cast" or "as" } conversion, Rest.First: Symbol { Package: null, Position.IsKnown: true } type }
                    && !Skipped.Holds(span) && !Thrown.Holds(span) && TypeSource.IsLanguage(conversion)
                    && NoSuchType(type.Name, span))
                    Emit(DotNet.UnknownType(type.Name, type.Position).Diagnostic, type.Position, $"unknown type {type.Name}", "unknown-type");
        }

        // A name with a dot may be of an assembly that is not loaded here.
        private bool NoSuchType(string name, TextRange at) =>
            name.IndexOfAny(['.', '/']) < 0 && !DotNet.TryFindType(name, out _)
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
