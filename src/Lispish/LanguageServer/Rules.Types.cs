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
            FullGenericNames();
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

        // A .NET generic type that is written in full is known by its own name, so its arguments are looked at apart.
        private void FullGenericNames()
        {
            if (!Text.Contains('<')) return;
            var types = new NamedTypesRule(Context);
            foreach (var node in TypePlace.Written(Text, Syntax.Top))
                if (!Opaque.Holds(new TextRange(node.Start, node.End)) && !Thrown.Holds(new TextRange(node.Start, node.End)))
                    Each(node);

            void Each(Node node)
            {
                foreach (var child in node.Children) Each(child);
                if (node.Kind != NodeKind.Atom) return;
                var written = Word(Text, node);
                if (!TypeNames.TrySplitGeneric(written, out var definition, out _) || !definition.Contains('.')) return;
                var (line, character) = Index.PositionOf(node.Start);
                types.TypeArgument(written, new SourcePosition(line + 1, character + 1),
                    new TextRange(node.Start, node.End));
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
                if (!headIsLocal && !Skipped.Holds(span) && !Thrown.Holds(span))
                    TypeArgumentsIn(form, span);

            if (Text.Contains("(Pid "))
                foreach (var node in TypePlace.Written(Text, Syntax.Top))
                    if (!Opaque.Holds(new TextRange(node.Start, node.End)) && !Thrown.Holds(new TextRange(node.Start, node.End)))
                        PidTypesIn(node);

            foreach (var (form, headIsLocal, _, span) in Judged)
            {
                // (typeof Type), (cast Type value) and (as Type value).
                if (headIsLocal || Skipped.Holds(span) || Thrown.Holds(span)
                    || form is not ({ Count: 2, First: Symbol { Name: "typeof" } } or { Count: 3, First: Symbol { Name: "cast" or "as" } })
                    || form is not { First: Symbol conversion, Rest.First: Symbol { Package: null, Position.IsKnown: true } type }
                    || !TypeSource.IsLanguage(conversion))
                    continue;
                // cast also takes a type that a defconversion of the program's own leads to.
                if (conversion.Name == "cast" && Context.Judgements.Conversions.LeadsTo(type.Name)) continue;
                if (OwnKind(type.Name) is { } kind) NotDotNet(conversion.Name, type, kind);
                else if (NoSuchType(type.Name, span)
                         || !Context.Names.Known.Contains(type.Name) && !File.Named(type.Name).Any()
                            && Context.Server.PlainExporter(File, type.Name) is not null)
                    Emit(DotNet.UnknownType(type.Name, type.Position).Diagnostic, type.Position, $"unknown type {type.Name}", "unknown-type");
            }
        }

        // What a name is, where the program makes it a type that .NET has no type for.
        private string? OwnKind(string name)
        {
            if (DotNet.TryFindWritten(name, out _) || Context.Server._crossFile.OriginOf(File, name) is not { File.IsBuiltIn: false } origin)
                return null;
            return origin.File.Named(origin.Name).Where(d => d.SymbolKind != 6).ToList() switch
            {
                [{ Head: "deftype" } or { Form: "deftype" }] => "a type that deftype makes",
                // A union of types alone, with no cases, is a .NET type.
                [{ Form: "defunion", SymbolKind: Definitions.Interface } union] =>
                    Context.Server.Parsed(origin.File).At(union.Start) is { } form
                    && form.Skip(2).Any(part => part is List && !MetaClause.Is(part)) ? "a union" : null,
                [{ Form: "defrecord" or "defunion" }] => "a record",
                _ => null
            };
        }

        private void NotDotNet(string form, Symbol type, string kind)
        {
            var message = $"{form}: {type.Name} is {kind}, which is not a .NET type";
            var hint = form == "cast"
                ? $"To fail for a value that is not one, write (expect {type.Name} value)."
                : $"To ask whether a value is one, write (matches? {type.Name} value).";
            Emit(new Diagnostic("Not a .NET type")
            {
                Primary = new Label(type.Position, $"{type.Name} is {kind}"),
                Text = message,
                Hint = hint
            }, type.Position, message, "unknown-type");
        }

        private void PidTypesIn(Node node)
        {
            foreach (var child in node.Children) PidTypesIn(child);
            if (Lists.At(node.Start) is not { Count: 2, First: Symbol { Name: "Pid" }, Rest.First: Symbol name } written
                || !name.Position.IsKnown)
                return;
            var named = Context.Named(File, Lists, quiet: true);
            if (named(name).Equals(TypeExpr.Any) && NoSuchType(name.Name, new TextRange(node.Start, node.End)))
            {
                Say(TypeSyntax.NoServer(name));
                return;
            }

            try
            {
                TypeSyntax.Read(written, named);
            }
            catch (EvalException error)
            {
                Say(error);
            }

            void Say(EvalException error) => Emit(error.Diagnostic, error.Position, error.Detail, "unknown-type");
        }

        private void CatchPattern(SExprBase pattern, TextRange at)
        {
            try
            {
                TryForm.CheckExceptionPattern(pattern, symbol =>
                {
                    if (DotNet.TryFindWritten(symbol.Name, out var type))
                        // The program's own exception types are not there before it runs, and may be named like .NET's.
                        return Context.Server._workspace.Files.Any(f => f.Named(symbol.Name).Any()) ? null : type;
                    // A name in lower case is most likely a variable, and is reported as one that is not defined.
                    if (symbol.Position.IsKnown && char.IsUpper(symbol.Name[0]) && NoSuchType(symbol.Name, at))
                    {
                        Emit(DotNet.UnknownType(symbol.Name, symbol.Position).Diagnostic, symbol.Position,
                            $"unknown type {symbol.Name}", "unknown-type");
                    }

                    return null;
                }, properties: true);
            }
            catch (EvalException error) when (error.Position.IsKnown)
            {
                Emit(error.Diagnostic, error.Position, error.Detail, "bad-form");
            }
        }

        // The types written in Type<...>:Member, Type:Member<...> and (new Type<...>).
        private void TypeArgumentsIn(List form, TextRange at)
        {
            var made = form.First is Symbol { Name: "new" } head && TypeSource.IsLanguage(head);
            var place = 0;
            foreach (var item in form)
            {
                if (item is Symbol { Position.IsKnown: true } symbol)
                {
                    if (symbol.Package is { } package)
                    {
                        TypeArgument(package, symbol.Position, at);
                        if (TypeNames.TrySplitGeneric(symbol.Name, out _, out var arguments))
                            foreach (var argument in arguments) Argument(argument, symbol.Position, at);
                    }
                    else if (made && place == 1)
                        TypeArgument(symbol.Name, symbol.Position, at);
                }

                place++;
            }
        }

        // Only what is inside angle brackets is judged here: a type that has none is reported by what reads it.
        public void TypeArgument(string written, SourcePosition position, TextRange at)
        {
            if (!TypeNames.TrySplitGeneric(written, out var definition, out var arguments)) return;
            // A generic type of the program's may have the name of one of Lispish's, such as Ref.
            var own = definition[..definition.IndexOf('<')];
            if (Context.Server._workspace.Files.Any(f => f.Definitions.Any(d => d.Name == own
                    || d.Name.StartsWith(own, StringComparison.Ordinal) && d.Name[own.Length..].StartsWith('<')))) return;
            if (BuiltInType.WrongArguments(written) is { } miscounted)
            {
                Emit(new Diagnostic("Wrong type arguments")
                {
                    Primary = new Label(position, "wrong number of types in < >"),
                    Hint = miscounted
                }, position, miscounted, "unknown-type");
                return;
            }

            // A union of the program's takes any type of Lispish's, and .NET only those it has a type for.
            var ofDotNet = DotNet.TryFindType(definition, out _);
            foreach (var argument in arguments) Argument(argument, position, at, ofDotNet);
        }

        private void Argument(string written, SourcePosition position, TextRange at, bool ofDotNet = false)
        {
            var name = written.EndsWith("[]", StringComparison.Ordinal) ? written[..^2] : written;
            var builtIn = BuiltInType.Named(TypeNames.TrySplitGeneric(name, out var definition, out _)
                ? definition[..definition.IndexOf('<')]
                : name) is not null;
            if (ofDotNet && builtIn && !DotNet.TryFindArgument(written, out _))
                Emit(DotNet.UnknownType(written, position).Diagnostic, position, $"unknown type {written}", "unknown-type");
            else if (TypeNames.TrySplitGeneric(name, out _, out _)) TypeArgument(name, position, at);
            else if (!builtIn && NoSuchType(name, at))
                Emit(DotNet.UnknownType(name, position).Diagnostic, position, $"unknown type {name}", "unknown-type");
        }

        // A name with a dot may be of an assembly that is not loaded here.
        private bool NoSuchType(string name, TextRange at) =>
            name.IndexOfAny(['.', '/']) < 0 && !DotNet.TryFindWritten(name, out _)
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

            // A definition's name says what its variables are, as in (defn pair<A> ...).
            bool Names(SExprBase code) => code is List { IsEmpty: false } list
                && (list.First is Symbol { Name: ['d', 'e', 'f', ..] }
                    && list.Take(2).OfType<Symbol>().Any(s => GenericName.Split(s.Name).Variables.Contains(name))
                    || list.Any(Names));

            return Forms(Text, Syntax.Top, MemberForms.Contains)
                .Any(m => m.Start <= at.Start && at.End <= m.End && Lists.At(m.Start) is { } form && Declares(form))
                || Syntax.Top.Any(n => n.Start <= at.Start && at.End <= n.End && Lists.At(n.Start) is { } top && Names(top));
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
            {
                if (headIsLocal || isStep || Skipped.Holds(span) || Thrown.Holds(span)) continue;
                if (form is { Count: > 2, First: Symbol { Name: "->" or "->>" or "doto" } thread } && TypeSource.IsLanguage(thread))
                    foreach (var call in ThreadedCalls(form))
                        CheckMember(call);
                else CheckMember(form);
            }
        }

        private void CheckMember(List call)
        {
            if (TypeSource.DotNetCall(call) is var (member, taken))
                foreach (var wrong in Evaluator.UnfitArguments(member, taken, KnownAs, TypeSource.IsLanguage, Context.Judgements, builtIn: true))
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
            {
                if (headIsLocal || isStep || Skipped.Holds(span) || Thrown.Holds(span)
                    || form.First is not Symbol { Name: "match" or "case" } match || !TypeSource.IsLanguage(match))
                    continue;
                if (match.Name == "case")
                    Context.Server.CaseRules(new CaseForm(Text, Index, form, KnownAs(form[1])?.Type, Policy), Findings, Seen);
                else
                    Context.Server.MatchRules(new MatchForm(Text, Index, form, Context.Records(), KnownAs(form[1])?.Type,
                        Context.ParameterDeclared(form[1]),
                        protocol => Context.Server.Extended(File, Lists, protocol), Context.SeesTest, Policy), Findings, Seen);
            }
        }
    }
}
