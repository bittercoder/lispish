namespace Lispish.LanguageServer;

// What the patterns of a match leave out or say twice, judged as match judges them when it runs, and in a strict file
// also by the type of what is matched.
internal sealed partial class Server
{
    private sealed record MatchForm(
        string Text, TextIndex Index, List Form, IReadOnlyDictionary<string, TypeExpr> Types, TypeExpr? Subject,
        TypeExpr? Declared, Func<string, HashSet<string>?> Extended, Func<string, bool> SeesTest, Policy Policy);

    private static bool IsHeaded(SExprBase pattern, string head) =>
        pattern is List { IsEmpty: false, First: Symbol first } && first.Name == head;

    // The fix that writes something before the bracket that closes a form.
    private static Fix[] AddedAtEnd(string text, TextIndex index, List form, string title, string added)
    {
        if (Parser.EndOfExpression(text, index.Offset(form.Position)) is not { } end) return [];
        var (line, character) = index.PositionOf(end - 1);
        return [new(title, [new Edit(new SourcePosition(line + 1, character + 1), 0, added)], Confidence.Suggestion)];
    }

    // The type of a subject whose values cannot be listed, if something is known of it. Of a literal more is known than
    // its type, which is not what to judge it by.
    private static TypeExpr? Listless(SExprBase matched, TypeExpr? subject) =>
        subject is null || TypeSyntax.IsLiteral(matched) || subject.Equals(TypeExpr.Any) && subject.Declared is null || subject is NamedType { Name: "Nothing" }
        || Unify.HasVariables(subject)
            ? null
            : SumTypes.Widened(subject);

    // A case with no default throws for a value that is none of those it lists.
    private void CaseRules(CaseForm match, List<Finding> findings, HashSet<(TextRange, string, string)> seen)
    {
        var (text, index, form, subject, policy) = match;
        if (!policy.Asks(Question.CaseOfInferredType) || !form.Position.IsKnown || form.Count < 3 || form.Count % 2 == 1
            || Listless(form[1], subject) is not { } whole)
            return;

        var parts = form.ToArray();
        var clauses = new System.Collections.Generic.List<CoverClause>();
        for (var i = 2; i + 1 < parts.Length; i += 2)
        {
            // What any other member of .NET holds is not known here.
            if (CaseValue(parts[i]) is not { } value) return;
            clauses.Add(new(value, false, false));
        }
        var known = CoverType.Of(whole);
        var missing = MatchCoverage.Missing(clauses, known.Ctors is null ? CoverType.Whole(whole) : known);
        if (missing.Count == 0 || SeverityOf("strict", Error) is not (> 0 and var shown)) return;

        var names = Suggest.Join([.. missing.Select(m => m.Said).Distinct()], "and");
        var keyword = form.First.Position;
        var diagnostic = new Diagnostic("Case does not cover every value")
        {
            Primary = new Label(keyword, $"nothing here matches {names}"),
            Text = $"case: not exhaustive, missing {names}",
            Hint = "Add a last form with no value before it, which is the result for any other value.",
            Fixes = AddedAtEnd(text, index, form, "Add a default", " nil")
        };
        var found = Diagnostics.From(text, diagnostic, keyword, diagnostic.Text, shown, "strict");
        if (seen.Add((found.Range, found.Message, "strict"))) findings.Add(found);

        static CoverPattern? CaseValue(SExprBase value)
        {
            if (value is List list)
            {
                var any = list.Select(CaseValue).ToList();
                return any.Contains(null) ? null : new CoverPattern.Or([.. any.Select(p => p!)]);
            }

            if (value is not Symbol { Package: { } package } symbol)
                return new CoverPattern.Con(CoverCtor.Constant(value), []);
            // A member of an enum is the same value however it is written.
            return DotNet.TryFindType(package, out var type) && type.IsEnum
                ? new CoverPattern.Con(CoverCtor.Constant(new KeywordValue(symbol.Name)), [])
                : null;
        }
    }

    private sealed record CaseForm(string Text, TextIndex Index, List Form, TypeExpr? Subject, Policy Policy);

    private void MatchRules(MatchForm match, List<Finding> findings, HashSet<(TextRange, string, string)> seen)
    {
        var (text, index, form, types, subject, parameter, extended, seesTest, policy) = match;
        var byInferred = policy.Asks(Question.CaseOfInferredType);
        var written = Inference.MatchClauses(form);
        // A form with a part left over is reported as that.
        if (!form.Position.IsKnown || written.Count == 0
            || written.Sum(c => c.Guard is null ? 2 : 4) != form.Count - 2)
            return;

        var hidden = new System.Collections.Generic.List<(Symbol Head, List Pattern, string Case, TypeDef Union)>();
        var clauses = written.Select(c => c.Pattern is KeywordValue { Name: "else" }
            ? new CoverClause(CoverPattern.Wild.Instance, c.Guard is not null, Else: true)
            : new CoverClause(CoverPatterns.Read(c.Pattern, Head), c.Guard is not null, Else: false)).ToList();
        var keyword = (Symbol)form.First;
        if (ReportHidden()) return;

        if (!clauses.All(c => c.Pattern.IsReadable)) return;

        void Add(Diagnostic diagnostic, SourcePosition at, int severity, string code)
        {
            if (SeverityOf(code, severity) is not (> 0 and var shown)) return;
            var found = Diagnostics.From(text, diagnostic, at, diagnostic.Text ?? diagnostic.Title, shown, code);
            if (seen.Add((found.Range, found.Message, code))) findings.Add(found);
        }

        if (MatchShape.Wrong(clauses) is { } wrong)
        {
            Add(new Diagnostic("Wrong pattern")
            {
                Primary = new Label(keyword.Position, wrong),
                Text = $"match: {wrong}",
                Hint = "Each case is matched once, and all of them are of one union."
            }, keyword.Position, Error, "bad-form");
            return;
        }

        var declared = MatchCoverage.Declared(parameter, clauses);
        // A case that says what it makes leaves some of the others without a use, so a clause for one of them warns.
        var indexed = subject is not null && TypeDefs.Of(subject) is { Definition: var sum } && SumTypes.IsIndexed(sum);
        var said = declared is not null ? parameter : byInferred || indexed ? subject : null;
        // Every case of a union is asked for, so a clause for one that an inferred value cannot be has to stay.
        var reachable = declared is not null ? CoverType.Of(parameter)
            : said is not null ? CoverType.Of(SumTypes.Widened(said))
            : CoverType.Unknown;
        var missing = MatchCoverage.Missing(clauses, declared ?? CoverType.Unknown);
        var code = "incomplete-match";
        var known = byInferred ? CoverType.Of(subject) : CoverType.Unknown;
        // A pattern for a class of the file's reads as one for Any, so says nothing of which members are left.
        if (byInferred && clauses.SelectMany(c => c.Pattern.Alternated).OfType<CoverPattern.OfType>()
                .Any(p => types.GetValueOrDefault(p.Name) is { } read && ClassConstraints.Beneath(read).Equals(TypeExpr.Any))
            && subject is UnionType { Choices: var members } && members.Any(m => m.Equals(TypeExpr.Any)))
            (byInferred, known) = (false, CoverType.Unknown);
        if (byInferred && Listless(form[1], subject) is { } whole)
        {
            var apart = written.Any(c => c.Pattern is VectorValue || IsHeaded(c.Pattern, "list") || IsHeaded(c.Pattern, "cons"));
            // The patterns of lists do not say what a type pattern can take, so a sequence is judged as one thing there.
            var typed = !apart && whole is TupleType or NamedType { Name: "List" or "Vector" }
                && clauses.Any(c => c.Pattern.Alternated.Any(p => p is CoverPattern.OfType of && Relations.Never(whole, of.Type)));
            // A dict pattern fits a shape that has its keys, which the patterns here do not say.
            var keyed = Intersection.ShapeIn(whole) is not null && written.Any(c => IsHeaded(c.Pattern, "dict"));
            // A list pattern takes apart any sequence but a string, which a sequence of unknown items may be.
            var sequence = apart && whole is NamedType { Name: "Seq" or "LazySeq", Arguments: [var item] }
                && Relations.Never(new NamedType("Char"), item) ? new NamedType("List", item) : null;
            if (sequence is not null) reachable = known = CoverType.Of(sequence);
            else if (typed || known.Ctors is null && !keyed)
            {
                known = CoverType.Whole(whole);
                if (typed || reachable.Ctors is null) reachable = known;
            }
        }

        if (known.Ctors is not null && MatchCoverage.Missing(clauses, known) is { Count: > 0 } more)
        {
            if (missing.Count == 0) code = "strict";
            missing = more;
        }

        if (missing.Count > 0) Incomplete();

        foreach (var useless in MatchCoverage.Unreachable(clauses, reachable))
        {
            var pattern = written[useless.Clause].Pattern;
            if (useless.Alternative is { } at && pattern is List { IsEmpty: false, First: Symbol { Name: "or" } } any
                && at + 1 < any.Count)
                pattern = any[at + 1];
            var position = pattern.Position.IsKnown ? pattern.Position : keyword.Position;
            var shown = Blame.ShownWithin(pattern, 60);
            var why = useless.Impossible
                ? $"no value of {said} fits {shown}"
                : $"earlier clauses fit all that {shown} does";
            Add(new Diagnostic("Unreachable clause")
            {
                Primary = new Label(position, why),
                Text = $"match: {why}",
                Hint = "Remove it, or move it before the clause that takes its values."
            }, position, Warning, "unreachable-clause");
        }

        void Incomplete()
        {
            var names = Suggest.Join([.. missing.Select(m => m.Said).Distinct()], "and");
            var patterns = missing.Select(m => m.Pattern).Distinct().ToList();
            Fix[] fixes = [];
            // A clause for a type, or for a case of another union, cannot stand beside the cases that are written.
            var family = clauses.SelectMany(c => c.Pattern.Alternated).OfType<CoverPattern.Con>()
                .FirstOrDefault(c => c.Ctor.Kind == CoverKind.Sum)?.Ctor.Family!.Id;
            var writable = missing.All(m => m.Writable && (family is null || m.Ctor is not ({ Kind: CoverKind.Type }
                or { Kind: CoverKind.Sum }) || m.Ctor.Family?.Id == family));
            if (writable)
                fixes = AddedAtEnd(text, index, form, "Add the missing cases", string.Concat(patterns.Select(p => $" {p} nil")));

            var one = subject is not null && TypeDefs.Of(subject) is { CaseName: { } only } ? only : null;
            Add(new Diagnostic("Match does not cover every case")
            {
                Primary = new Label(keyword.Position, $"nothing here fits {names}"),
                Text = $"match: not exhaustive, missing {names}",
                Hint = !writable || patterns.Contains("_")
                    ? "Add :else with a result for the rest."
                    : one is null
                    ? $"Add a clause for {string.Join(" and ", patterns)}, or :else with a result for the rest."
                    : $"The value is always the case {one}, but match asks for every case of its union. Add :else with a result, "
                      + "or read the fields by their keys.",
                Fixes = fixes
            }, keyword.Position, Error, code);
        }

        // The pattern of a case or a record is read as a type's where its test is not in scope. That stops the program
        // where another pattern is read as a case or it is not written as a type's, and otherwise binds the whole value.
        bool ReportHidden()
        {
            if (hidden.Count == 0) return false;
            var wrong = MatchShape.Wrong(clauses, out var beside);
            var at = hidden.FindIndex(h => h.Head.Name == beside || PatternRefusal.Of(h.Pattern) is not null);
            // Other errors in the patterns are reported below.
            if (at < 0 && wrong is not null) return false;
            var (head, pattern, name, union) = hidden[Math.Max(at, 0)];
            var refused = PatternRefusal.Of(pattern) is not null;
            var kind = union.Kind == TypeDefKind.Sum ? "case" : "record";
            var said = refused ? MatchShape.NotReadAs(kind, head.Name)
                : wrong is not null ? MatchShape.Unseen($"{wrong} here", head.Name)
                : MatchShape.Unseen($"{pattern.ToSyntax()} binds the whole value to {pattern[1].ToSyntax()}", head.Name);
            var position = head.Position.IsKnown ? head.Position : keyword.Position;
            Add(new Diagnostic(kind == "case" ? "Case read as a type" : "Record read as a type")
            {
                Primary = new Label(position, said),
                Text = $"match: {said}",
                Hint = MatchShape.HowToSee(head.Name, name, union.Module is { Length: > 0 } module ? module : null)
            }, position, refused || wrong is not null ? Error : Warning, "bad-form");
            return true;
        }

        PatternHead? Head(Symbol head, List pattern)
        {
            var type = types.GetValueOrDefault(head.Name) ?? Evaluator.TypeWithoutRunning(head, Session);
            if (type is null) return null;
            // A class or an interface of the program's is read as Any, which would fit what every other pattern does.
            if (type is DeclaredProtocol { Protocol: var protocol })
                return new PatternHead.Named(type, member => extended(protocol) is not { } names
                    || Evaluator.Carriers(member).All(c => BuiltinType.OfDotNet(c) is { } held && names.Contains(held.Name)));
            if (type.Equals(TypeExpr.Any) && type.Declared is null)
                return new PatternHead.Named(new NamedType(head.Name));
            var use = TypeDefs.Of(type);
            var name = head.Name[(head.Name.LastIndexOf('/') + 1)..];
            // A pattern of a whole union is a type's, and needs no test in scope.
            var isCase = use is { Definition.Kind: TypeDefKind.Sum, CaseName: not null };
            if (use is not null && (isCase || type is DeclaredType { IsRecord: true }) && !seesTest(head.Name))
            {
                hidden.Add((head, pattern, use.CaseName ?? use.Definition.Name, use.Definition));
                return new PatternHead.Named(type);
            }

            return use is { Definition.Kind: not TypeDefKind.Choice }
                && use.Definition.Case(use.CaseName ?? use.Definition.Name) is { } found
                && (found.Name == name || type is DeclaredType { IsRecord: true })
                ? new PatternHead.Case(use.Definition, found.Name)
                : new PatternHead.Named(type);
        }
    }
}
