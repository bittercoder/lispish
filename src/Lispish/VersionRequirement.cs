using System.Globalization;
using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>
/// The version of Lispish that a project asks for, such as 0.1 or 1.2.3: that version or a later one, before the next
/// that may break it. That is the next major version, or while the major number is 0 the next minor one.
/// </summary>
internal sealed partial class VersionRequirement
{
    private readonly (int Major, int Minor, int Patch) _number;
    private readonly string[] _prerelease;

    private VersionRequirement(string written, (int, int, int) number, string[] prerelease) =>
        (Written, _number, _prerelease) = (written, number, prerelease);

    public string Written { get; }

    /// <summary>The first version that is too late, as major.minor.</summary>
    public string Limit => _number.Major == 0 ? $"0.{_number.Minor + 1L}" : $"{_number.Major + 1L}.0";

    /// <summary>Null if what is written is not major.minor, major.minor.patch or major.minor.patch-prerelease.</summary>
    public static VersionRequirement? Parse(string written)
    {
        var match = Shape().Match(written);
        if (!match.Success || !Number(match.Groups["major"], out var major) || !Number(match.Groups["minor"], out var minor)
            || !Number(match.Groups["patch"], out var patch))
            return null;
        var prerelease = match.Groups["prerelease"] is { Success: true } label ? label.Value.Split('.') : [];
        return new VersionRequirement(written, (major, minor, patch), prerelease);
    }

    private static bool Number(Group group, out int number)
    {
        number = 0;
        return !group.Success || int.TryParse(group.Value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    /// <summary>
    /// What a project written for a runtime asks for: its major and minor numbers, or all of a prerelease's version,
    /// which nothing shorter would accept.
    /// </summary>
    public static string ForNewProject(string runtime) =>
        runtime.Contains('-') ? runtime : runtime[..runtime.LastIndexOf('.')];

    /// <summary>A version as a package has it, with all three numbers: 0.4 is 0.4.0.</summary>
    public static string AsPackage(string written) => written.Contains('-')
        ? written
        : string.Join('.', written.Split('.').Concat(["0", "0"]).Take(3));

    /// <summary>Whether a runtime of this version, such as 0.2.0-rc.1, can run a project that asks for this.</summary>
    public bool IsMetBy(string runtime)
    {
        var running = Parse(runtime)!;
        // The limit is on the numbers alone: 0.2.0-rc.1 already has what 0.2 changes.
        var within = _number.Major == 0
            ? running._number.Major == 0 && running._number.Minor == _number.Minor
            : running._number.Major == _number.Major;
        return within && Compare(running, this) >= 0;
    }

    public bool IsBefore(int major, int minor) => (_number.Major, _number.Minor).CompareTo((major, minor)) < 0;

    /// <summary>Whether this version is later than the runtime's.</summary>
    public bool IsAfter(string runtime) => Compare(this, Parse(runtime)!) > 0;

    // As semantic versioning orders them.
    private static int Compare(VersionRequirement a, VersionRequirement b)
    {
        if (a._number.CompareTo(b._number) is var numbers and not 0) return numbers;
        // A release comes after its prereleases.
        if (a._prerelease.Length == 0 || b._prerelease.Length == 0)
            return b._prerelease.Length.CompareTo(a._prerelease.Length);
        for (var i = 0; i < Math.Min(a._prerelease.Length, b._prerelease.Length); i++)
            if (ComparePart(a._prerelease[i], b._prerelease[i]) is var part and not 0) return part;
        return a._prerelease.Length.CompareTo(b._prerelease.Length);
    }

    // Numbers compare as numbers, however long, and come before words.
    private static int ComparePart(string a, string b)
    {
        var (numberA, numberB) = (a.All(char.IsAsciiDigit), b.All(char.IsAsciiDigit));
        if (numberA != numberB) return numberA ? -1 : 1;
        if (!numberA) return string.CompareOrdinal(a, b);
        var (x, y) = (a.TrimStart('0'), b.TrimStart('0'));
        return x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y);
    }

    [GeneratedRegex(@"^(?<major>[0-9]+)\.(?<minor>[0-9]+)(\.(?<patch>[0-9]+)(-(?<prerelease>[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*))?)?\z")]
    private static partial Regex Shape();
}
