using System.Reflection;

namespace Lispish;

internal static class LispishVersion
{
    /// <summary>
    /// The version the build was given, such as 0.2.0 or 0.2.0-rc.1. The assembly's own version has only the numbers,
    /// so this is read from the informational one, without the commit that the SDK puts after a +.
    /// </summary>
    public static string Current { get; } = typeof(LispishVersion).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
}
