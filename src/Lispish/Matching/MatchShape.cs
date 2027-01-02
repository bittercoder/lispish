namespace Lispish;

// What is wrong with the patterns of a match beyond what they leave out: cases of two sums together, a type beside a
// case, and a case or type that is matched twice.
internal static class MatchShape
{
    public static string? Wrong(IReadOnlyList<CoverClause> clauses)
    {
        var alternatives = clauses.Where(c => !c.Else).SelectMany(c => c.Pattern.Alternated).ToList();
        var cases = alternatives.OfType<CoverPattern.Con>().Where(c => c.Ctor.Kind == CoverKind.Sum).ToList();
        if (cases.Count > 0)
        {
            var first = cases[0].Ctor;
            var union = first.Family!.Id[(first.Family.Id.LastIndexOf('/') + 1)..];
            if (alternatives.OfType<CoverPattern.OfType>().FirstOrDefault() is { } other)
                return $"{other.Name} is not a case of {union}";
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

    public static string HowToSee(string test, string? module) =>
        $"Export {test}? from {module ?? "the module that defines it"}, and name it in :refer if the require has one.";

    private static string? Twice(IEnumerable<string> names)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return names.FirstOrDefault(n => !seen.Add(n));
    }
}
