namespace Lispish.Tests;

/// <summary>What the coverage of a match says, against trying every value of small types.</summary>
public sealed class MatchCoveragePropertyTests
{
    private sealed record Value(string Key, params Value[] Args);

    private static readonly Value Junk = new("junk");

    private static readonly TypeExpr Bool = new NamedType("Boolean");

    private static readonly TypeDef Small = TypeDef.Sum("", "small", [], () =>
        [new("a", []), new("b", [new("x", Bool)])]);

    private static readonly TypeDef Big = TypeDef.Sum("", "big", [], () =>
    [
        new("leaf", []),
        new("pair", [new("l", Small.Reference()), new("r", Bool)]),
        new("one", [new("x", Small.Reference())])
    ]);

    private static readonly TypeDef Nat = TypeDef.Sum("", "nat", [], Naturals);

    private static TypeCase[] Naturals() => [new("z", []), new("s", [new("n", Nat.Reference())])];

    private static readonly TypeExpr[] Subjects = [Bool, Small.Reference(), Big.Reference(), Nat.Reference()];

    private static IEnumerable<Value> Values(CoverType type, int depth)
    {
        if (type.Ctors is not { } ctors || depth == 0) yield break;
        foreach (var ctor in ctors)
        foreach (var args in Products([.. Enumerable.Range(0, ctor.Arity).Select(at => Values(ctor.Field(at), depth - 1).ToArray())]))
            yield return new(ctor.Key, args);
    }

    private static IEnumerable<Value[]> Products(Value[][] choices) =>
        choices.Aggregate((IEnumerable<Value[]>)[[]], (so, next) => so.SelectMany(s => next.Select(n => (Value[])[.. s, n])));

    // Every value that could get to a match, whatever its type.
    private static readonly Value[] Anything = AnyOf(3);

    private static Value[] AnyOf(int depth)
    {
        if (depth == 0) return [];
        var inner = AnyOf(depth - 1);
        var cases = new[] { Small, Big, Nat }.SelectMany(d => CoverFamily.Of(d, "", _ => CoverType.Unknown).Ctors);
        return
        [
            Junk,
            .. CoverFamily.Bool.Ctors.Select(c => new Value(c.Key)),
            .. cases.SelectMany(c => Products([.. Enumerable.Repeat(inner, c.Arity)]).Select(args => new Value(c.Key, args)))
        ];
    }

    private static bool Fits(CoverPattern pattern, Value value) => pattern switch
    {
        CoverPattern.Wild => true,
        CoverPattern.Or or => or.Alternatives.Any(a => Fits(a, value)),
        CoverPattern.Con con => con.Ctor.Key == value.Key && con.Args.Zip(value.Args).All(p => Fits(p.First, p.Second)),
        _ => false
    };

    private static bool Fits(Witness witness, Value value) =>
        witness.Ctor is null || witness.Ctor.Key == value.Key && witness.Args.Zip(value.Args).All(p => Fits(p.First, p.Second));

    private static CoverPattern Pattern(Random random, CoverType type, int depth)
    {
        if (type.Ctors is not { } ctors || depth == 0 || random.Next(4) == 0) return CoverPattern.Wild.Instance;
        if (random.Next(8) == 0) return new CoverPattern.Or([Pattern(random, type, depth), Pattern(random, type, depth)]);
        var ctor = ctors[random.Next(ctors.Count)];
        return new CoverPattern.Con(ctor, [.. Enumerable.Range(0, ctor.Arity).Select(at => Pattern(random, ctor.Field(at), depth - 1))]);
    }

    private static CoverPattern AsPattern(Witness witness) => witness.Ctor is null
        ? CoverPattern.Wild.Instance
        : new CoverPattern.Con(witness.Ctor, [.. witness.Args.Select(AsPattern)]);

    [Fact]
    public void Nothing_missing_is_missed_and_nothing_covered_is_reported()
    {
        var random = new Random(48);
        for (var round = 0; round < 1500; round++)
        {
            var subject = CoverType.Of(Subjects[random.Next(Subjects.Length)]);
            var clauses = Enumerable.Range(0, random.Next(1, 7))
                .Select(_ => new CoverClause(Pattern(random, subject, 2), random.Next(8) == 0, false)).ToList();
            var values = Values(subject, 4).ToList();
            var left = values.Where(v => !clauses.Any(c => !c.Guarded && Fits(c.Pattern, v))).ToList();

            var missing = MatchCoverage.Missing(clauses, subject);

            // A first clause that is a name leaves nothing to find.
            Assert.True(left.Count > 0 == missing.Count > 0,
                $"{string.Join(" | ", clauses)}: {left.Count} left, missing {string.Join(' ', missing.Select(w => w.Pattern))}");
            foreach (var witness in missing)
            {
                var named = values.Where(v => Fits(witness, v)).ToList();
                Assert.NotEmpty(named);
                Assert.All(named, v => Assert.Contains(v, left));
            }

            var filled = clauses.Concat(missing.Select(w => new CoverClause(AsPattern(w), false, false))).ToList();
            Assert.Empty(MatchCoverage.Missing(filled, subject));
            if (MatchCoverage.Missing(clauses, CoverType.Unknown).Count > 0) Assert.NotEmpty(missing);
        }
    }

    [Fact]
    public void A_clause_is_useless_only_where_no_value_gets_to_it()
    {
        var random = new Random(48);
        for (var round = 0; round < 400; round++)
        {
            var subject = CoverType.Of(Subjects[random.Next(Subjects.Length)]);
            var clauses = Enumerable.Range(0, random.Next(2, 6))
                .Select(_ => new CoverClause(Pattern(random, subject, 2), random.Next(8) == 0, false)).ToList();
            var typed = Values(subject, 4).ToList();
            var found = MatchCoverage.Unreachable(clauses, subject);

            for (var i = 0; i < clauses.Count; i++)
            {
                var earlier = clauses.Take(i).Where(c => !c.Guarded).ToList();
                var reached = Anything.Any(v => Fits(clauses[i].Pattern, v) && !earlier.Any(c => Fits(c.Pattern, v)));
                var possible = typed.Any(v => Fits(clauses[i].Pattern, v));
                Assert.Equal(!reached || !possible, found.Any(u => u.Clause == i && u.Alternative is null)
                    || found.Count(u => u.Clause == i) == clauses[i].Pattern.Alternated.Count());
            }
        }
    }
}
