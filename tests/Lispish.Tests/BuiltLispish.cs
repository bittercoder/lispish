using System.Diagnostics;

namespace Lispish.Tests;

internal static class BuiltLispish
{
    /// <summary>How to start the build of lispish that is beside these tests.</summary>
    public static ProcessStartInfo StartInfo(params string[] arguments)
    {
        var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        return new ProcessStartInfo(host, [Path.Combine(AppContext.BaseDirectory, "Lispish.dll"), .. arguments]);
    }
}
