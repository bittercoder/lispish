using System.Diagnostics;
using System.Text.Json;

namespace Lispish.Tests;

/// <summary>What the two projects that are released say about themselves as .NET tool packages.</summary>
public class PackagingTests
{
    [Theory]
    [InlineData("Lispish", "lispish")]
    [InlineData("Lispish.Web", "lispish-web")]
    public void A_released_project_is_packed_as_a_tool_with_its_details(string project, string name)
    {
        var folder = Path.Combine(Root(), "src", project);
        var properties = Properties(Path.Combine(folder, project + ".csproj"),
            "PackageId", "PackAsTool", "ToolCommandName", "Version", "Description", "Authors",
            "PackageLicenseExpression", "RepositoryUrl", "PackageProjectUrl", "PackageReadmeFile");

        Assert.Equal(name, properties["PackageId"]);
        Assert.Equal("true", properties["PackAsTool"]);
        Assert.Equal(name, properties["ToolCommandName"]);
        Assert.Equal("MIT", properties["PackageLicenseExpression"]);
        Assert.Equal("https://github.com/bittercoder/lispish", properties["RepositoryUrl"]);
        Assert.Equal("https://bittercoder.github.io/lispish/", properties["PackageProjectUrl"]);
        Assert.Equal("Alex Henderson", properties["Authors"]);
        Assert.NotEqual("Package Description", properties["Description"]);
        Assert.Equal("README.md", properties["PackageReadmeFile"]);
        Assert.Contains($"dotnet tool install --global {name}", File.ReadAllText(Path.Combine(folder, "README.md")));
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
