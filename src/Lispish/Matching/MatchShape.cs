namespace Lispish;

// What is wrong with the patterns of a match beyond what they leave out: cases of two sums together, a type beside a
// case, and a case or type that is matched twice.
internal static class MatchShape
{
    public static string? Wrong(IReadOnlyList<CoverClause> clauses) => Wrong(clauses, out _);

    /// <param name="beside">The name of the type pattern that stands beside cases, where that is what is wrong.</param>
    public static string? Wrong(IReadOnlyList<CoverClause> clauses, out string? beside)
    {
        beside = null;
        var alternatives = clauses.Where(c => !c.Else).SelectMany(c => c.Pattern.Alternated).ToList();
        var cases = alternatives.OfType<CoverPattern.Con>().Where(c => c.Ctor.Kind == CoverKind.Sum).ToList();
        if (cases.Count > 0)
        {
            var first = cases[0].Ctor;
            var union = first.Family!.Id[(first.Family.Id.LastIndexOf('/') + 1)..];
            if (alternatives.OfType<CoverPattern.OfType>().FirstOrDefault() is { } other)
                return $"{(beside = other.Name)} is not a case of {union}";
            if (cases.FirstOrDefault(c => c.Ctor.Family!.Id != first.Family.Id) is { } stray)
            {
                var id = stray.Ctor.Family!.Id;
                return $"{first.Name} is a case of {union}, but {stray.Ctor.Name} is a case of {id[(id.LastIndexOf('/') + 1)..]}";
            }
        }

        // Only what fits every value of its case or type says the same thing twice.
        var covering = clauses.Where(c => !c.Else && !c.Guarded).SelectMany(c => c.Pattern.Alternated)
            .Where(p => p.IsShallow).ToList();
        var twice = Twice(covering.OfType<CoverPattern.OfType>().Select(t => t.Name))
            ?? Twice(covering.OfType<CoverPattern.Con>().Where(c => c.Ctor.Kind == CoverKind.Sum).Select(c => c.Ctor.Name));
        return twice is null ? null : $"{twice} is matched twice";
    }

    public static string NotReadAs(string kind, string written) => Unseen($"{written} is not read as a {kind}", written);

    // Why a pattern of a case is read as a type's.
    public static string Unseen(string said, string written) => $"{said}, as {written}? is not in scope";

    // The test is looked for by the name that the pattern writes, which a :rename gives the case and not its test.
    public static string HowToSee(string written, string name, string? module)
    {
        var local = written[(written.LastIndexOf('/') + 1)..];
        var from = module ?? "the module that defines it";
        return local == name
            ? $"Export {name}? from {from}, and name it in :refer if the require has one."
            : $"{name} is renamed to {local}, so rename its test too: add {name}? to :refer and ({name}? {local}?) to :rename. "
              + $"{from} has to export {name}?.";
    }

    private static string? Twice(IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return names.FirstOrDefault(n => !seen.Add(n));
    }
}
