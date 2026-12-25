using System.Reflection;

namespace Lispish;

internal static class LispishVersion
{
    private static readonly string Built = typeof(LispishVersion).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    private static readonly AsyncLocal<string?> Pretended = new();

    /// <summary>
    /// The version the build was given, such as 0.2.0 or 0.2.0-rc.1. The assembly's own version has only the numbers,
    /// so this is read from the informational one, without the commit that the SDK puts after a +.
    /// </summary>
    public static string Current => Pretended.Value ?? Built;

    /// <summary>
    /// For tests, whose recorded output must not change with a release: has <see cref="Current"/> be another version in
    /// what this thread goes on to do and start, until it is given null.
    /// </summary>
    internal static void Pretend(string? version) => Pretended.Value = version;
}
