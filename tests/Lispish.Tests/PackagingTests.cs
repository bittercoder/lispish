using System.Diagnostics;
using System.Text.Json;

namespace Lispish.Tests;

/// <summary>What the projects that are released say about themselves as packages, and that a release has them all.</summary>
public class PackagingTests
{
    // Installing and running the packed tools, as a release does, checks their names. It does not notice these missing.
    [Theory]
    [InlineData("Lispish", "dotnet tool install --global")]
    [InlineData("Lispish.Web", "dotnet tool install --global")]
    [InlineData("Lispish.Abstractions", "dotnet add package")]
    public void A_released_package_says_what_it_is_and_how_to_install_it(string project, string install)
    {
        var folder = Path.Combine(Root(), "src", project);
        var properties = Properties(Path.Combine(folder, project + ".csproj"),
            "PackageId", "Description", "PackageLicenseExpression", "RepositoryUrl", "PackageReadmeFile");

        Assert.NotEqual("Package Description", properties["Description"]);
        Assert.NotEmpty(properties["PackageLicenseExpression"]);
        Assert.NotEmpty(properties["RepositoryUrl"]);
        Assert.Contains($"{install} {properties["PackageId"]}",
            File.ReadAllText(Path.Combine(folder, properties["PackageReadmeFile"])));
    }

    // The push to NuGet.org is allowed for packages whose names start with lispish, and pushes every one that was
    // packed.
    [Fact]
    public void ARelease_PacksEveryPackageThatThereIs()
    {
        var workflow = File.ReadAllText(Path.Combine(Root(), ".github", "workflows", "release.yml"));
        var packaged = Directory.GetFiles(Path.Combine(Root(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(project => File.ReadAllText(project).Contains("<PackageId>"))
            .ToList();

        Assert.Equal(3, packaged.Count);
        Assert.All(packaged, project =>
        {
            Assert.Contains($"dotnet pack src/{Path.GetFileNameWithoutExtension(project)} -c Release", workflow);
            Assert.StartsWith("lispish", Properties(project, "PackageId")["PackageId"]);
        });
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
        // One property alone is written as it is, and several as JSON.
        if (names is [var only]) return new() { [only] = output.Trim() };
        using var json = JsonDocument.Parse(output);
        return json.RootElement.GetProperty("Properties").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString()!);
    }
}
