namespace Lispish;

/// <summary>Finds the names that were probably meant, and writes them into a sentence, for an error's hint.</summary>
internal static class Suggest
{
    private const int MaxSimilar = 3;
    private const int MaxListed = 10;

    /// <summary>The candidates closest to the name, or none if none is close enough to be a likely slip.</summary>
    public static IReadOnlyList<string> Similar(string name, IEnumerable<string> candidates)
    {
        // A short name is a letter or two from too many others for that to mean anything.
        var allowed = name.Length < 3 ? 0 : name.Length < 6 ? 1 : 2;
        var found = new System.Collections.Generic.List<(string Name, int Distance)>();
        foreach (var candidate in candidates.Distinct(StringComparer.Ordinal))
        {
            // A name starting % is the library's own, and not one to write.
            if (candidate == name || candidate.StartsWith('%') && !name.StartsWith('%')) continue;
            if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase)) found.Add((candidate, 0));
            else if (Math.Abs(candidate.Length - name.Length) <= allowed
                && Distance(name, candidate) is var distance && distance <= allowed)
                found.Add((candidate, distance));
        }

        if (found.Count == 0) return [];
        var closest = found.Min(f => f.Distance);
        return found.Where(f => f.Distance == closest).Select(f => f.Name).Order(StringComparer.Ordinal)
            .Take(MaxSimilar).ToList();
    }

    // A member of an enum is found whatever its case and hyphens, so a slip in one is judged without them.
    public static IReadOnlyList<string> SimilarMembers(string written, IEnumerable<string> members)
    {
        static string Plain(string name) => name.Replace("-", "").ToLowerInvariant();
        var byPlain = members.DistinctBy(Plain).ToDictionary(Plain);
        if (byPlain.TryGetValue(Plain(written), out var same) && same != written) return [same];
        return [.. Similar(Plain(written), byPlain.Keys).Select(plain => byPlain[plain])];
    }

    public static string? DidYouMean(IReadOnlyList<string> names) =>
        names.Count == 0 ? null : $"Did you mean {Join(names, "or")}?";

    /// <summary>
    /// "Did you mean :units?" for a name that is, or is near, one of those that keywords name, or null. A name that is
    /// one of them was written as something other than a keyword.
    /// </summary>
    public static string? DidYouMeanKeyword(string? meant, IEnumerable<string> names) =>
        meant is null ? null
        : names.Contains(meant) ? $"Did you mean :{meant}?"
        : DidYouMean([.. Similar(meant, names).Select(n => ":" + n)]);

    /// <summary>"1 row" or "2 rows".</summary>
    public static string Plural(int count, string word) => $"{count} {word}{(count == 1 ? "" : "s")}";

    /// <summary>"a, b and c", cut short if there are many.</summary>
    public static string Join(IReadOnlyList<string> names, string last = "and")
    {
        if (names.Count > MaxListed)
            return $"{string.Join(", ", names.Take(MaxListed))} and {names.Count - MaxListed} more";
        return names.Count == 1
            ? names[0]
            : $"{string.Join(", ", names.Take(names.Count - 1))} {last} {names[^1]}";
    }

    // The number of letters to add, drop, change or swap with a neighbour to make one name the other.
    private static int Distance(string a, string b)
    {
        var (before, previous, current) = (new int[b.Length + 1], new int[b.Length + 1], new int[b.Length + 1]);
        for (var j = 0; j <= b.Length; j++) previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var change = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1], previous[j]) + 1, previous[j - 1] + change);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    current[j] = Math.Min(current[j], before[j - 2] + 1);
            }

            (before, previous, current) = (previous, current, before);
        }

        return previous[b.Length];
    }
}
