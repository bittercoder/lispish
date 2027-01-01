using System.Collections;
using System.Runtime.CompilerServices;

namespace Lispish.Tests;

/// <summary>
/// What <c>Between</c> and <c>Never</c> say of generated types, against which generated values <c>Accepts</c> takes. The
/// failures known today are listed in <c>Fixtures/type-relation-failures.txt</c>, so a new one and a fixed one both fail.
/// Set <c>LISPISH_RECORD_RELATIONS=1</c> to write the list again.
/// </summary>
public sealed class TypeRelationPropertyTests
{
    private const string Known = "type-relation-failures.txt";

    [Fact]
    public void EveryKindOfTypeHasAGenerator()
    {
        using var samples = new TypeSamples();
        var kinds = typeof(TypeExpr).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(TypeExpr)) && !t.IsAbstract);

        Assert.Equal(kinds.Select(t => t.Name).Order(), samples.Kinds.Keys.Select(t => t.Name).Order());
        Assert.All(samples.Kinds, kind => Assert.All(kind.Value(), sample => Assert.IsType(kind.Key, sample.Type)));
    }

    [Fact]
    public void TheRelationsAgreeWithAdmissionExceptWhereListed()
    {
        using var samples = new TypeSamples();
        var found = new Failures(samples);
        found.Check();

        var actual = found.Listed();
        if (System.Environment.GetEnvironmentVariable("LISPISH_RECORD_RELATIONS") == "1")
            File.WriteAllText(Path.Combine(SourceFolder(), "..", "Fixtures", Known), actual);
        else
        {
            var known = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", Known)).ReplaceLineEndings("\n");
            var expected = known.Split('\n').ToHashSet();
            var now = actual.Split('\n').ToHashSet();
            Assert.True(known == actual,
                "The type relations fail differently from what is listed. Check each line, then record the list again with "
                + $"LISPISH_RECORD_RELATIONS=1.\nNow:\n{string.Join('\n', now.Except(expected))}\n"
                + $"No longer:\n{string.Join('\n', expected.Except(now))}");
        }
    }

    [Fact]
    public void RelateAgreesWithAdmission()
    {
        using var samples = new TypeSamples();
        var found = new Failures(samples);
        found.CheckRelate();

        Assert.Equal("", found.Listed());
    }

    private static string SourceFolder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    private sealed class Failures
    {
        private readonly TypeSample[] _samples;
        private readonly SExprBase[] _values;
        private readonly BitArray[] _admitted;
        private readonly int[][] _taken;
        private readonly Func<SExprBase, SExprBase, bool> _passes;
        private readonly Dictionary<string, (int Count, string Example)> _failures = new(StringComparer.Ordinal);

        public Failures(TypeSamples samples)
        {
            _passes = samples.Passes;
            _samples = [.. samples.Kinds.Values.SelectMany(kind => kind())];
            _values = [.. samples.Junk().Concat(_samples.SelectMany(s => s.Members)).DistinctBy(Written)];
            _admitted = [.. _samples.Select(s => new BitArray([.. _values.Select(v => Admits(s.Type, v))]))];
            _taken = [.. _admitted.Select(bits => Enumerable.Range(0, _values.Length).Where(i => bits[i]).ToArray())];
        }

        public void Check()
        {
            for (var a = 0; a < _samples.Length; a++)
            {
                var given = _samples[a].Type;
                foreach (var member in _samples[a].Members)
                    if (!Admits(given, member)) Fail("Accepts refuses a member", Kind(given), $"{given} <- {Written(member)}");

                for (var b = 0; b < _samples.Length; b++) Pair(a, b);
            }
        }

        public void CheckRelate()
        {
            for (var a = 0; a < _samples.Length; a++)
            for (var b = 0; b < _samples.Length; b++)
            {
                var (given, wanted) = (_samples[a].Type, _samples[b].Type);
                var (kinds, pair) = ($"{Kind(given)} -> {Kind(wanted)}", $"{given} -> {wanted}");
                if (Asked("Relate", kinds, pair, () => (Answer?)Relations.Relate(given, wanted).Answer) is { } answer)
                {
                    var missed = _taken[a].Where(i => !_admitted[b][i]).ToList();
                    var shared = _taken[a].Where(i => _admitted[b][i]).ToList();
                    if (answer == Answer.Yes && missed.Count > 0)
                        Fail("Relate says Yes, a value is refused", kinds, $"{pair}: {Written(_values[missed[0]])}");
                    if (answer == Answer.No && shared.Count > 0)
                        Fail("Relate says No, a value fits both", kinds, $"{pair}: {Written(_values[shared[0]])}");
                }

                var either = new UnionType(given, wanted);
                if (Asked("Relate", kinds, pair, () => (Answer?)Relations.Relate(given, either).Answer) is { } widened
                    && widened != Answer.Yes)
                    Fail("Relate does not say Yes of a type into a union with it", kinds, $"{given} -> {either}: {widened}");
            }
        }

        private void Pair(int a, int b)
        {
            var (given, wanted) = (_samples[a].Type, _samples[b].Type);
            var (kinds, pair) = ($"{Kind(given)} -> {Kind(wanted)}", $"{given} -> {wanted}");
            var shared = _taken[a].Where(i => _admitted[b][i]).ToList();

            if (Asked("Between", kinds, pair, () => (Fit?)TypeRules.Between(given, wanted)) is { } fit)
            {
                var missed = _taken[a].Where(i => !_admitted[b][i]).ToList();
                if (fit == Fit.Always && missed.Count > 0)
                    Fail("Between says Always, a value is refused", kinds, $"{pair}: {Written(_values[missed[0]])}");
                if (fit == Fit.Never && shared.Count > 0) Shares("Between says Never", kinds, pair, shared);
            }

            if (Asked("Never", kinds, pair, () => (bool?)Unify.Never(given, wanted)) == true && shared.Count > 0)
                Shares("Never is true", kinds, pair, shared);

            var either = new UnionType(given, wanted);
            if (Asked("Between", kinds, pair, () => (Fit?)TypeRules.Between(given, either)) is { } widened && widened != Fit.Always)
                Fail("Between does not say Always of a type into a union with it", kinds, $"{given} -> {either}: {widened}");
        }

        // The relation is true of items that never fit, but for the collections with none, which a policy may well report.
        private void Shares(string claim, string kinds, string pair, List<int> shared)
        {
            var empty = shared.All(i => IsEmptyCollection(_values[i]));
            Fail($"{claim}, a value fits both{(empty ? " (only empty collections)" : "")}", kinds,
                $"{pair}: {Written(_values[shared[0]])}");
        }

        public string Listed() => string.Concat(_failures.OrderBy(f => f.Key, StringComparer.Ordinal)
            .Select(f => $"{f.Key} | {f.Value.Count} | {f.Value.Example}\n"));

        private bool Admits(TypeExpr type, SExprBase value) =>
            Asked("Accepts", Kind(type), $"{type} <- {Written(value)}",
                () => (bool?)TypeRules.Accepts(value, type, _passes)) == true;

        private T? Asked<T>(string question, string kinds, string example, Func<T?> ask) where T : struct
        {
            try
            {
                return ask();
            }
            catch (Exception e)
            {
                Fail($"{question} throws {e.GetType().Name}", kinds, example);
                return null;
            }
        }

        // The shortest example of a class is the one listed, and of two as short, the first in order.
        private void Fail(string claim, string kinds, string example)
        {
            var key = $"{claim} | {kinds}";
            var (count, shortest) = _failures.GetValueOrDefault(key);
            var better = shortest is null || example.Length < shortest.Length
                || example.Length == shortest.Length && string.CompareOrdinal(example, shortest) < 0;
            _failures[key] = (count + 1, better ? example : shortest!);
        }

        private static string Kind(TypeExpr type) => type switch
        {
            NamedType { Name: "nil" or "Any" or "Object" or "Nothing" or "Seq" } named => named.Name,
            NamedType named when TypeRules.Sequences.Contains(named.Name) => "collection",
            NamedType named when Unify.IsNumber(named.Name) => "number",
            NamedType named when named.Name.StartsWith("System.", StringComparison.Ordinal) => ".NET",
            NamedType => "atom",
            _ => type.GetType().Name.Replace("Type", "")
        };

        // The keys of a map and the items of a set come out in an order that differs from one process to the next.
        private static string Written(SExprBase value) => value switch
        {
            MapValue map => $"{{{string.Join(' ', map.Items.Select(e => $"{Written(e.Key)} {Written(e.Value)}").Order(StringComparer.Ordinal))}}}",
            SetValue set => $"#{{{string.Join(' ', set.Items.Select(Written).Order(StringComparer.Ordinal))}}}",
            VectorValue vector => $"[{string.Join(' ', vector.Items.Select(Written))}]",
            ClosureValue => "a function",
            // Every sequence made here ends.
            LazySeq lazy => $"(lazy {string.Join(' ', Lispish.Sequences.Items(lazy).Select(Written))})",
            DotNetObject { Value: System.Array } array => $"({string.Join(' ', TypeRules.Items(array)!.Select(Written).Prepend("array"))})",
            AtomCell => "an atom",
            DotNetObject held => $"a {held.Value.GetType().Name}",
            _ => $"{value.ToSyntax()}{(value is DoubleValue ? "d" : "")}"
        };

        private static bool IsEmptyCollection(SExprBase value) =>
            value is List or VectorValue or SetValue or MapValue or DotNetObject { Value: System.Array }
            && TypeRules.LengthOf(value) == 0;
    }
}
