using System.Diagnostics;

namespace Lispish.Tests;

/// <summary>
/// A folder holding a NuGet feed of two small packages, made for this run of the tests: Greeter depends on Words. Its
/// nuget.config uses only that feed, and a package folder of its own, so the tests need no network and leave nothing.
/// </summary>
public sealed class Feed : IDisposable
{
    private readonly ScriptFolder _folder = new();

    // Names no other run has used, as the process cannot unload what it loaded.
    public string Id { get; } = "T" + Guid.NewGuid().ToString("N")[..8];
    public string Greeter => $"{Id}.Greeter";
    public string Words => $"{Id}.Words";
    public string Path => _folder.Path;

    public Feed()
    {
        System.Environment.SetEnvironmentVariable("LISPISH_PACKAGE_CACHE", System.IO.Path.Combine(Path, "cache"));
        _folder.Write("nuget.config", """
            <configuration>
              <config><add key="globalPackagesFolder" value="packages" /></config>
              <packageSources><clear /><add key="feed" value="feed" /></packageSources>
            </configuration>
            """);
        Directory.CreateDirectory(System.IO.Path.Combine(Path, "feed"));

        Pack(Words, "1.0.0", $$"""namespace {{Id}}; public static class Words { public static string Hello => "hello"; }""");
        Pack(Words, "2.0.0", $$"""namespace {{Id}}; public static class Words { public static string Hello => "howdy"; }""");
        Pack(Greeter, "1.0.0",
            $$"""namespace {{Id}}; public static class Greeter { public static string Greet(string name) => Words.Hello + " " + name; }""",
            $"<PackageReference Include=\"{Words}\" Version=\"1.0.0\" />");
    }

    private void Pack(string id, string version, string source, string references = "")
    {
        var project = $"src/{id}-{version}";
        _folder.Write($"{project}/Code.cs", source);
        var file = _folder.Write($"{project}/{id}.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Version>{version}</Version>
              </PropertyGroup>
              <ItemGroup>{references}</ItemGroup>
            </Project>
            """);

        var start = new ProcessStartInfo("dotnet", ["pack", file, "-o", System.IO.Path.Combine(Path, "feed")])
        {
            RedirectStandardOutput = true
        };
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException(output);
    }

    public (int Code, string Log, string Errors) Run(string source)
    {
        var name = $"{Guid.NewGuid():N}.lsp";
        _folder.Write(name, "(define (say x) (.Append log x))\n" + source);
        return _folder.Run(System.IO.Path.Combine(Path, name));
    }

    // The scripts have to be where nuget.config is.
    public void Dispose() => _folder.Dispose();
}

public class PackageTests(Feed feed) : IClassFixture<Feed>
{
    [Fact]
    public void Loads_a_package_and_those_it_depends_on()
    {
        var result = feed.Run($"""
            (package "{feed.Greeter}" "1.0.0")
            (say ({feed.Id}.Greeter:Greet "bob"))
            (say ", ")
            (say {feed.Id}.Words:Hello)
            """);
        Assert.Equal((0, "hello bob, hello", ""), result);
    }

    [Fact]
    public void Asking_again_for_what_is_loaded_does_nothing() =>
        Assert.Equal((0, "hello", ""), feed.Run($"""
            (package "{feed.Words}" "1.0.0")
            (package "{feed.Words}" "1.0.0")
            (say {feed.Id}.Words:Hello)
            """));

    [Fact]
    public void Another_version_of_a_loaded_package_is_an_error()
    {
        var (code, _, errors) = feed.Run($"""
            (package "{feed.Words}" "1.0.0")
            (package "{feed.Words}" "2.0.0")
            """);
        Assert.Equal(1, code);
        Assert.Contains($"{feed.Words} 1.0.0 is already loaded", errors);
    }

    [Fact]
    public void A_package_that_cannot_be_found_is_reported_and_forgotten()
    {
        var (code, log, errors) = feed.Run($"""
            (try (package "{feed.Id}.Missing" "1.0.0") (catch System.Exception e (say "caught ")))
            (package "{feed.Words}" "1.0.0")
            (say {feed.Id}.Words:Hello)
            (package "{feed.Id}.Missing" "1.0.0")
            """);
        Assert.Equal((1, "caught hello"), (code, log));
        Assert.Contains("NU1101", errors);
        Assert.Contains("line 5", errors);
    }

    [Theory]
    [InlineData("(package \"A\")")]
    [InlineData("(package 'A \"1.0\")")]
    [InlineData("(package \"A\" \"\")")]
    public void Errors(string source) =>
        Assert.Contains("package expects (package \"id\" \"version\")", feed.Run(source).Errors);
}
