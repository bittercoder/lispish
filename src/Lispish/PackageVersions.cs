namespace Lispish;

/// <summary>
/// As much of NuGet's versions as it takes to say whether one that is loaded will do for what is asked for.
/// </summary>
internal static class PackageVersions
{
    // 1.0, 1.0.0 and 1.0.0.0 are one version to NuGet, as are two that differ only after a +.
    public static string Normalised(string version)
    {
        var (numbers, label) = Parts(version.Split('+')[0].ToLowerInvariant());
        return System.Version.TryParse(numbers.Contains('.') ? numbers : numbers + ".0", out var parsed)
            ? $"{parsed.Major}.{parsed.Minor}.{Math.Max(parsed.Build, 0)}.{Math.Max(parsed.Revision, 0)}"
              + (label is null ? "" : "-" + label)
            : version.Split('+')[0].ToLowerInvariant();
    }

    /// <summary>
    /// Whether a floating version, such as 1.*, or a range, such as [1.0,2.0), allows this version. A plain version
    /// allows only itself.
    /// </summary>
    public static bool Allows(string requested, string version)
    {
        requested = requested.Trim();
        if (requested is ['[' or '(', .., ']' or ')']) return InRange(requested, version);
        return requested.Contains('*')
            ? Floats(requested.ToLowerInvariant(), Normalised(version))
            : Normalised(requested) == Normalised(version);
    }

    private static bool InRange(string range, string version)
    {
        var bounds = range[1..^1].Split(',', StringSplitOptions.TrimEntries);
        if (bounds is [var only]) return range is ['[', .., ']'] && Normalised(only) == Normalised(version);
        if (bounds is not [var low, var high]) return false;
        return (low.Length == 0 || Compare(version, low) is var above && (above > 0 || above == 0 && range[0] == '['))
            && (high.Length == 0 || Compare(version, high) is var below && (below < 0 || below == 0 && range[^1] == ']'));
    }

    // 1.* and 1.2.* stand for releases that start so; with a - after them, for prereleases too.
    private static bool Floats(string requested, string version)
    {
        var (numbers, label) = Parts(requested);
        var (have, haveLabel) = Parts(version);
        if (label is null && haveLabel is not null) return false;
        if (label is not null && haveLabel is not null && !haveLabel.StartsWith(label.TrimEnd('*'), StringComparison.Ordinal))
            return false;
        if (!numbers.Contains('*')) return Normalised(numbers) == have;
        var fixedParts = numbers[..numbers.IndexOf('*')].Split('.', StringSplitOptions.RemoveEmptyEntries);
        return have.Split('.').Take(fixedParts.Length).SequenceEqual(fixedParts);
    }

    // Numbers first; then a release is after its prereleases, whose labels are compared part by part.
    private static int Compare(string one, string other)
    {
        var (first, firstLabel) = Parts(Normalised(one));
        var (second, secondLabel) = Parts(Normalised(other));
        if (!System.Version.TryParse(first, out var a) || !System.Version.TryParse(second, out var b))
            return string.CompareOrdinal(first, second);
        if (a.CompareTo(b) is not 0 and var numbers) return numbers;
        if (firstLabel is null || secondLabel is null)
            return (firstLabel is null ? 1 : 0) - (secondLabel is null ? 1 : 0);
        var (left, right) = (firstLabel.Split('.'), secondLabel.Split('.'));
        foreach (var (x, y) in left.Zip(right))
        {
            var part = int.TryParse(x, out var i) && int.TryParse(y, out var j)
                ? i.CompareTo(j)
                : string.CompareOrdinal(x, y);
            if (part != 0) return part;
        }

        return left.Length.CompareTo(right.Length);
    }

    private static (string Numbers, string? Label) Parts(string version)
    {
        var dash = version.IndexOf('-');
        return dash < 0 ? (version, null) : (version[..dash], version[(dash + 1)..]);
    }
}
