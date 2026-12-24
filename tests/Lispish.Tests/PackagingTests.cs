using System.Diagnostics;
using System.Text.Json;

namespace Lispish.Tests;

/// <summary>What the two projects that are released say about themselves as .NET tool packages.</summary>
public class PackagingTests
{
    // Installing and running the packed tools, as a release does, checks their names. It does not notice these missing.
    [Theory]
    [InlineData("Lispish")]
    [InlineData("Lispish.Web")]
    public void A_released_package_says_what_it_is_and_how_to_install_it(string project)
    {
        var folder = Path.Combine(Root(), "src", project);
        var properties = Properties(Path.Combine(folder, project + ".csproj"),
            "PackageId", "Description", "PackageLicenseExpression", "RepositoryUrl", "PackageReadmeFile");

        Assert.NotEqual("Package Description", properties["Description"]);
        Assert.NotEmpty(properties["PackageLicenseExpression"]);
        Assert.NotEmpty(properties["RepositoryUrl"]);
        Assert.Contains($"dotnet tool install --global {properties["PackageId"]}",
            File.ReadAllText(Path.Combine(folder, properties["PackageReadmeFile"])));
    }

    private static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Lispish.slnx"))) root = root.Parent!;
        return root.FullName;
    }

    private static Dictionary<string, string> Properties(string project, params string[] names)
    {
        var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        var start = new ProcessStartInfo(host, ["msbuild", project, "-getProperty:" + string.Join(',', names), "-nologo"])
        {
            RedirectStandardOutput = true
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        using var json = JsonDocument.Parse(output);
        return json.RootElement.GetProperty("Properties").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString()!);
    }
}
