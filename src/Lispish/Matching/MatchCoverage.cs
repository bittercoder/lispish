namespace Lispish;

/// <summary>One clause of a <c>match</c>.</summary>
internal sealed record CoverClause(CoverPattern Pattern, bool Guarded, bool Else);

/// <summary>A value that no clause fits, as the pattern that would.</summary>
/// <param name="Ctor">How it is made, or null for any value.</param>
/// <param name="Args">What it is made of.</param>
internal sealed record Witness(CoverCtor? Ctor, IReadOnlyList<Witness> Args)
{
    public static readonly Witness Any = new(null, []);

    /// <summary>The pattern that fits what is missing, with field names where nothing inside is told apart.</summary>
    public string Pattern => Ctor is { Kind: CoverKind.Sum or CoverKind.Record } && IsShallow
        ? $"({string.Join(' ', Ctor.Fields.Prepend(Ctor.Qualifier + Ctor.Name))})"
        : Ctor is { Kind: CoverKind.Type } ? $"({Ctor.Name} x)" : Nested;

    /// <summary>Whether <see cref="Pattern"/> can be written: a type that takes arguments, or a shape, is no head of a pattern.</summary>
    public bool Writable => !Pattern.Contains("((", StringComparison.Ordinal) && !Pattern.Contains("({", StringComparison.Ordinal);

    // Inside another pattern, names would have to differ from each other, so there are none.
    private string Nested => Ctor switch
    {
        null => "_",
        { Kind: CoverKind.Sum or CoverKind.Record } =>
            $"({string.Join(' ', Args.Select(a => a.Nested).Prepend(Ctor.Qualifier + Ctor.Name))})",
        { Kind: CoverKind.List } => ListPattern(),
        { Kind: CoverKind.Type } => $"({Ctor.Name} _)",
        { Kind: CoverKind.Other } => "_",
        _ => Ctor.Name
    };

    /// <summary>How an error names it: a case, a type or a value by itself where that says all.</summary>
    public string Said => Ctor is { Kind: CoverKind.Sum or CoverKind.Record or CoverKind.Type or CoverKind.Other } && IsShallow
        ? Ctor.Name
        : Pattern;

    private bool IsShallow => Args.All(a => a.Ctor is null);

    private string ListPattern()
    {
        if (Ctor!.Name == "empty") return "(list)";
        var items = new System.Collections.Generic.List<string>();
        var at = this;
        while (at.Ctor is { Kind: CoverKind.List, Name: "cons" })
        {
            items.Add(at.Args[0].Nested);
            at = at.Args[1];
        }

        if (at.Ctor is null) items.Add("& _");
        return $"(list {string.Join(' ', items)})";
    }
}

/// <summary>A clause, or an alternative of its <c>or</c>, that never fits.</summary>
/// <param name="Clause">The index of the clause.</param>
/// <param name="Alternative">The index of the alternative, or null for the whole clause.</param>
/// <param name="Impossible">Whether no value of the matched type fits, rather than earlier clauses taking all that do.</param>
internal sealed record Useless(int Clause, int? Alternative, bool Impossible);

/// <summary>
/// Which values the clauses of a <c>match</c> leave out, and which clauses never fit: Maranget's usefulness algorithm
/// over the constructors that a value can have. It is what <c>match</c>, <c>check</c> and the editor all ask.
/// </summary>
internal static class MatchCoverage
{
    private const int Limit = 64;

    /// <summary>The patterns that would cover what the clauses leave out. Guarded clauses cover nothing.</summary>
    /// <param name="clauses">The clauses in order.</param>
    /// <param name="subject">
    /// The type of what is matched, or <see cref="CoverType.Unknown"/> to judge by the patterns alone, which asks for
    /// every case of a sum, and for true and false or the empty and non-empty list only where two clauses take them apart.
    /// </param>
    public static IReadOnlyList<Witness> Missing(IReadOnlyList<CoverClause> clauses, CoverType subject)
    {
        if (clauses.Any(c => c.Else && !c.Guarded)) return [];
        var rows = clauses.Where(c => !c.Guarded).Select(c => new[] { c.Pattern }).ToList();
        var written = clauses.SelectMany(c => c.Pattern.Alternated).OfType<CoverPattern.Con>().ToList();
        var top = written.Select(c => c.Ctor.Kind).ToList();
        var claimed = subject.Ctors is not null || top.Contains(CoverKind.Sum)
            || top.Count(k => k == CoverKind.Bool) > 1 || top.Count(k => k == CoverKind.List) > 1;
        return [.. Missing(rows, [(subject, claimed)], written).Select(w => w[0]).Where(w => w.Ctor is not null)];
    }

    /// <summary>
    /// What the declared type of a matched parameter says of the cases that are needed, or null where the patterns alone
    /// say as much: it is neither of some cases only nor of a sum whose cases say which instance they make.
    /// </summary>
    public static CoverType? Declared(TypeExpr? declared, IReadOnlyList<CoverClause> clauses)
    {
        if (declared is null || Sums(declared) is not { } sums) return null;
        var indexed = sums.Any(s => SumTypes.IsIndexed(s.Definition));
        if (!indexed && sums.All(s => s.CaseName is null)) return null;
        if (CoverType.Of(declared).Ctors is not { } ctors) return null;
        // Cases of another sum are judged by the patterns, which say what is wrong with them.
        var stray = clauses.SelectMany(c => c.Pattern.Alternated).OfType<CoverPattern.Con>()
            .Any(c => c.Ctor.Kind == CoverKind.Sum && ctors.All(known => known.Family?.Id != c.Ctor.Family!.Id));
        if (stray) return null;
        // What the fields are declared is left to strict mode, unless it decides which cases there are.
        return indexed
            ? CoverType.Of(declared)
            : CoverType.Of(() => [.. ctors.Select(c => c with { Field = static _ => CoverType.Unknown })]);
    }

    private static IReadOnlyList<TypeDefUse>? Sums(TypeExpr type)
    {
        IReadOnlyList<TypeExpr> members;
        if (type is UnionType union) members = union.Choices;
        else if (TypeDefs.Of(type) is not { } use) return null;
        else if (use.Definition.Kind == TypeDefKind.Choice) members = use.Definition.Members;
        else return use.Definition.Kind == TypeDefKind.Sum ? [use] : null;

        var found = members.Select(Sums).ToList();
        return found.Contains(null) ? null : [.. found.SelectMany(s => s!)];
    }

    // What is matched is told apart as its guarded clauses say too, so their patterns are given for the first column.
    private static System.Collections.Generic.List<Witness[]> Missing(
        System.Collections.Generic.List<CoverPattern[]> rows, IReadOnlyList<(CoverType Type, bool Claimed)> columns,
        IReadOnlyList<CoverPattern>? written = null)
    {
        if (columns.Count == 0) return rows.Count == 0 ? [[]] : [];
        rows = Expanded(rows);
        var (type, claimed) = columns[0];
        var heads = rows.Select(r => r[0]).Where(p => p is CoverPattern.Con or CoverPattern.OfType).ToList();
        var rest = columns.Skip(1).ToArray();
        // A column is expanded only when a pattern looks into it, which is what ends the walk of a recursive type.
        var looking = heads.Count > 0 ? heads : written;
        var domain = looking is null || looking.Count == 0 && type.Ctors is null ? null : type.Ctors ?? Implied(looking, claimed);
        // Which of these a type fits, such as an interface that a record has, cannot be told here.
        if (domain is not null && domain.Any(c => c.Type is null)
            && heads.Any(h => h is CoverPattern.OfType { Type: not NamedType { Name: "Object" or "Any" } }))
            (domain, claimed) = (null, false);
        if (domain is null)
        {
            // Where nothing has to be covered, a column of constants or types is taken to be.
            var left = rows.Where(r => r[0] is CoverPattern.Wild || !claimed && heads.Count > 0 && r[0] is not CoverPattern.Opaque);
            return [.. Missing([.. left.Select(r => r[1..])], rest).Select(w => (Witness[])[Witness.Any, .. w])];
        }

        var found = new System.Collections.Generic.List<Witness[]>();
        foreach (var ctor in domain.SelectMany(c => Halves(c, heads)))
        {
            var inside = claimed || type.Ctors is not null || ctor.Kind == CoverKind.Sum;
            var fields = Enumerable.Range(0, ctor.Arity).Select(at => (type.Ctors is null ? CoverType.Unknown : ctor.Field(at), inside));
            var narrowed = rows.SelectMany(r => Specialized(r, ctor)).ToList();
            foreach (var witness in Missing(narrowed, [.. fields, .. rest]))
                found.Add([new Witness(ctor, witness[..ctor.Arity]), .. witness[ctor.Arity..]]);
            if (found.Count >= Limit) break;
        }

        return found;
    }

    // A class that one pattern takes as (C :exact) and another as (C :derived) is taken apart into the two, which
    // together are all of it.
    private static IEnumerable<CoverCtor> Halves(CoverCtor ctor, IReadOnlyList<CoverPattern> heads)
    {
        if (ctor.Type is not { } type || ctor.Kind != CoverKind.Type) return [ctor];
        var bounded = heads.OfType<CoverPattern.OfType>()
            .Where(p => p is { Inner: CoverPattern.Wild, HasProperties: false })
            .Select(p => p.Type).OfType<BoundedType>().Where(b => b.Type.Equals(type))
            .DistinctBy(ClassConstraints.ModeOf).Where(b => ClassConstraints.ModeOf(b) is not null).ToList();
        return bounded.Count < 2 ? [ctor] : bounded.Select(half => ctor with { Type = half });
    }

    // The constructors of a column that no type is known for, as the patterns in it say.
    private static IReadOnlyList<CoverCtor>? Implied(IReadOnlyList<CoverPattern> heads, bool claimed)
    {
        var made = heads.OfType<CoverPattern.Con>().Select(c => c.Ctor).Where(c => c.Family is not null).ToList();
        if (made.Count == 0 || made.Select(c => c.Family!.Id).Distinct().Count() > 1) return null;
        var family = made[0].Family!;
        return family.Kind is CoverKind.Sum or CoverKind.Record || claimed
            ? Fitting(family.Ctors, made)
            : [.. made.DistinctBy(c => c.Key)];
    }

    // Where the cases that are written say that they make one instance of their sum, only the cases that can make it are
    // asked for, as the value may well be of that instance. Where they say different things, all of them are.
    private static IReadOnlyList<CoverCtor> Fitting(IReadOnlyList<CoverCtor> all, IReadOnlyList<CoverCtor> written)
    {
        var said = all.Where(c => c.As is not null && written.Any(w => w.Key == c.Key))
            .Select(c => c.As!.Declared?.Arguments).OfType<IReadOnlyList<TypeExpr>>().ToList();
        if (said.Count == 0 || said.Any(one => said.Any(other => !Together(one, other)))) return all;
        return [.. all.Where(c => c.As?.Declared is not { } instance
            || said.All(one => Together(instance.Arguments, one)))];

        static bool Together(IReadOnlyList<TypeExpr> one, IReadOnlyList<TypeExpr> other) =>
            one.Zip(other).All(p => Unify.HasVariables(p.First) || Unify.HasVariables(p.Second)
                || !Relations.Refuses(p.First, p.Second));
    }

    private static System.Collections.Generic.List<CoverPattern[]> Expanded(System.Collections.Generic.List<CoverPattern[]> rows) =>
        rows.Any(r => r[0] is CoverPattern.Or)
            ? [.. rows.SelectMany(r => r[0].Alternated.Select(a => (CoverPattern[])[a, .. r[1..]]))]
            : rows;

    private static bool Is(CoverCtor pattern, CoverCtor ctor) =>
        pattern.Key == ctor.Key || ctor.IsEnum && pattern.Value is { } written && DotNet.SameMember(ctor.Value!, written);

    private static bool Covers(TypeExpr wanted, CoverCtor ctor) =>
        wanted is NamedType { Name: "Object" or "Any" } && ctor.Kind != CoverKind.Nil
        || ctor.Type is { } given && Relations.Fits(given, wanted);

    private static IEnumerable<CoverPattern[]> Specialized(CoverPattern[] row, CoverCtor ctor)
    {
        var wild = Enumerable.Repeat((CoverPattern)CoverPattern.Wild.Instance, ctor.Arity);
        switch (row[0])
        {
            case CoverPattern.Wild:
                yield return [.. wild, .. row[1..]];
                break;
            case CoverPattern.Con con when Is(con.Ctor, ctor):
                yield return [.. con.Args, .. row[1..]];
                break;
            case CoverPattern.OfType { HasProperties: false } of
                when Covers(of.Type, ctor) || ctor is { Kind: CoverKind.Type, Type: { } member } && of.Takes?.Invoke(member) == true:
                if (ctor.Kind == CoverKind.Type) yield return [of.Inner, .. row[1..]];
                else if (of.Inner is CoverPattern.Wild) yield return [.. wild, .. row[1..]];
                break;
        }
    }

    /// <summary>The clauses and alternatives that never fit.</summary>
    public static IReadOnlyList<Useless> Unreachable(IReadOnlyList<CoverClause> clauses, CoverType subject)
    {
        var found = new System.Collections.Generic.List<Useless>();
        var earlier = new System.Collections.Generic.List<CoverPattern[]>();
        for (var i = 0; i < clauses.Count; i++)
        {
            if (clauses[i].Else) continue;
            var alternatives = clauses[i].Pattern.Alternated.ToList();
            var here = earlier.ToList();
            var useless = new System.Collections.Generic.List<Useless>();
            for (var a = 0; a < alternatives.Count; a++)
            {
                var alternative = alternatives.Count == 1 ? (int?)null : a;
                if (Impossible(alternatives[a], subject)) useless.Add(new(i, alternative, true));
                else if (!Useful(here, [alternatives[a]])) useless.Add(new(i, alternative, false));
                here.Add([alternatives[a]]);
            }

            if (alternatives.Count > 1 && useless.Count == alternatives.Count)
                found.Add(new(i, null, useless.All(u => u.Impossible)));
            else found.AddRange(useless);
            if (!clauses[i].Guarded) earlier.Add([clauses[i].Pattern]);
        }

        return found;
    }

    private static bool Impossible(CoverPattern pattern, CoverType type)
    {
        if (type.Ctors is not { } ctors) return false;
        switch (pattern)
        {
            case CoverPattern.Con con:
                return ctors.FirstOrDefault(c => Is(con.Ctor, c)) is not { } ctor
                    ? ctors.All(c => c.Kind != CoverKind.Type
                        || con.Ctor.Type is { } given && Relations.Never(given, c.Type!) && !EqualAsNumbers(given, c.Type!))
                    : con.Args.Select((a, at) => Impossible(a, ctor.Field(at))).Any(impossible => impossible);
            case CoverPattern.OfType of:
                return ctors.All(c => c.Type is { } given && Relations.Never(given, of.Type));
            default:
                return false;
        }
    }

    // Numbers of different types may be equal, so 1 fits a Double.
    private static bool EqualAsNumbers(TypeExpr written, TypeExpr matched)
    {
        var number = new NamedType("Number");
        return !Relations.Never(written, number) && !Relations.Never(matched, number);
    }

    // Whether some value fits the row and none of the rows before. No column is taken to have only the values that its
    // patterns name, as a value of any type can get to a match.
    private static bool Useful(System.Collections.Generic.List<CoverPattern[]> rows, CoverPattern[] row)
    {
        if (row.Length == 0) return rows.Count == 0;
        rows = Expanded(rows);
        var rest = row[1..];
        switch (row[0])
        {
            case CoverPattern.Or or:
                return or.Alternated.Any(a => Useful(rows, [a, .. rest]));
            case CoverPattern.Con con:
                return Useful([.. rows.SelectMany(r => Specialized(r, con.Ctor))], [.. con.Args, .. rest]);
            case CoverPattern.OfType of:
                return Useful([.. rows.SelectMany(r => Typed(r, of.Type))], [of.Inner, .. rest]);
            default:
                return Useful([.. rows.Where(r => r[0] is CoverPattern.Wild).Select(r => r[1..])], rest);
        }

        static IEnumerable<CoverPattern[]> Typed(CoverPattern[] row, TypeExpr type)
        {
            if (row[0] is CoverPattern.Wild) yield return [CoverPattern.Wild.Instance, .. row[1..]];
            else if (row[0] is CoverPattern.OfType { HasProperties: false } covering
                     && (covering.Type.Equals(type) || Relations.Fits(type, covering.Type)))
                yield return [covering.Inner, .. row[1..]];
        }
    }
}
