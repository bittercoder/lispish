using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Lispish.Tests;

/// <summary>A test that needs the feed's packages, which are skipped where they cannot be made. See <see cref="Feed.Supported"/>.</summary>
public sealed class PackageFactAttribute : FactAttribute
{
    public PackageFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        SkipUnless = nameof(Feed.Supported);
        SkipType = typeof(Feed);
        Skip = "the SDK has no reference pack for this framework";
    }
}

/// <summary>As <see cref="PackageFactAttribute"/>, for a theory.</summary>
public sealed class PackageTheoryAttribute : TheoryAttribute
{
    public PackageTheoryAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        SkipUnless = nameof(Feed.Supported);
        SkipType = typeof(Feed);
        Skip = "the SDK has no reference pack for this framework";
    }
}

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

    // Each feed has a cache of its own, given to what uses it and never set for this process: other classes' feeds are
    // in use at the same time, and one that is disposed takes its folder with it, under any build still running there.
    private string Cache => System.IO.Path.Combine(Path, "cache");

    /// <summary>
    /// Whether the SDK in use carries the reference pack for the running framework. The feed has no other source, so
    /// where it doesn't, as with the net10.0 tests run by SDK 11, the packages can't be made.
    /// </summary>
    public static bool Supported { get; } = CarriesReferencePack();

    private static bool CarriesReferencePack()
    {
        // The dotnet the tests start is the first on the PATH, whatever DOTNET_ROOT says of the one that runs them.
        var dotnet = (System.Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator)
            .SelectMany(d => new[] { "dotnet", "dotnet.exe" }.Select(n => System.IO.Path.Combine(d, n)))
            .FirstOrDefault(File.Exists);
        if (dotnet is null) return true;
        var root = System.IO.Path.GetDirectoryName(new FileInfo(dotnet).ResolveLinkTarget(true)?.FullName ?? dotnet);
        var packs = System.IO.Path.Combine(root!, "packs", "Microsoft.NETCore.App.Ref");
        return Directory.Exists(packs)
            && Directory.GetDirectories(packs, $"{System.Environment.Version.Major}.*").Length > 0;
    }

    public Feed()
    {
        if (!Supported) return;
        _folder.Write("nuget.config", """
            <configuration>
              <config><add key="globalPackagesFolder" value="packages" /></config>
              <packageSources><clear /><add key="feed" value="feed" /></packageSources>
            </configuration>
            """);
        Directory.CreateDirectory(System.IO.Path.Combine(Path, "feed"));

        // Each pack is a run of the SDK. Greeter's restore reads the feed, so it must finish before anything else writes
        // there: a restore that opens a nupkg another pack is still writing fails with a file lock. The two packs
        // with no references only write to the feed, so those can run together afterwards.
        Pack(Words, "1.0.0", $$"""namespace {{Id}}; public static class Words { public static string Hello => "hello"; }""");
        Pack(Greeter, "1.0.0",
            $$"""namespace {{Id}}; public static class Greeter { public static string Greet(string name) => Words.Hello + " " + name; }""",
            $"<PackageReference Include=\"{Words}\" Version=\"1.0.0\" />");
        Parallel.Invoke(
            () => Pack(Words, "2.0.0", $$"""namespace {{Id}}; public static class Words { public static string Hello => "howdy"; }"""),
            // The same assembly version as 1.0.0, as many packages keep from one release to the next.
            () => Pack(Words, "1.1.0", $$"""namespace {{Id}}; public static class Words { public static string Hello => "hiya"; }""",
                properties: "<AssemblyVersion>1.0.0.0</AssemblyVersion>"));
    }

    public void Pack(string id, string version, string source, string references = "", string properties = "")
    {
        var project = $"src/{id}-{version}";
        _folder.Write($"{project}/Code.cs", source);
        Build(project, id, version, references, properties);
    }

    private void Build(string project, string id, string version, string references, string properties)
    {
        // One at a time: tests run side by side, and a restore reads what another may be writing into the feed.
        using var packing = _packing.EnterScope();
        var file = _folder.Write($"{project}/{id}.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net{System.Environment.Version.Major}.0</TargetFramework>
                <Version>{version}</Version>
                {properties}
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

    /// <summary>
    /// Packs a Lispish library with the .csproj that site/making-libraries.md has: its .lsp files are under the folder
    /// named for the first part of their modules' names.
    /// </summary>
    public void PackLibrary(string id, string version, (string Name, string Text)[] files, string? code = null,
        string references = "")
    {
        // Once for all the tests that ask for it, which run at the same time.
        lock (_packing)
        {
            if (!File.Exists(System.IO.Path.Combine(Path, "feed", $"{id}.{version}.nupkg")))
                Pack(id, version, files, code, references);
        }
    }

    private readonly Lock _packing = new();

    private void Pack(string id, string version, (string Name, string Text)[] files, string? code, string references)
    {
        var project = $"src/{id}-{version}";
        foreach (var (name, text) in files) _folder.Write($"{project}/{name}", text);
        if (code is not null)
        {
            _folder.Write($"{project}/Code.cs", code);
            references += $"<Reference Include=\"Lispish.Abstractions\" Private=\"false\" HintPath=\""
                + System.IO.Path.Combine(AppContext.BaseDirectory, "Lispish.Abstractions.dll") + "\" />";
        }

        var folder = files[0].Name.Split('/')[0];
        Build(project, id, version, $"""
            <EmbeddedResource Include="{folder}\**\*.lsp" LogicalName="lispish/{folder}/%(RecursiveDir)%(Filename).lsp" WithCulture="false" />
            {references}
            """, "");
    }

    /// <summary>Puts lispish.abstractions in the feed, made of the assembly that the tests run with.</summary>
    public void AddAbstractions()
    {
        lock (_packing)
        {
            var made = System.IO.Path.Combine(Path, "feed", $"lispish.abstractions.{LispishVersion.Current}.nupkg");
            if (File.Exists(made)) return;
            using var package = System.IO.Compression.ZipFile.Open(made, System.IO.Compression.ZipArchiveMode.Create);
            System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(package,
                System.IO.Path.Combine(AppContext.BaseDirectory, "Lispish.Abstractions.dll"),
                "lib/net10.0/Lispish.Abstractions.dll");
            using var nuspec = new StreamWriter(package.CreateEntry("lispish.abstractions.nuspec").Open());
            nuspec.Write($"""
                <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
                  <metadata>
                    <id>lispish.abstractions</id><version>{LispishVersion.Current}</version>
                    <authors>tests</authors><description>tests</description>
                  </metadata>
                </package>
                """);
        }
    }

    /// <summary>Gives the assemblies in a package a time that is the same for every package.</summary>
    public void Stamp(string id, string version)
    {
        using var package = System.IO.Compression.ZipFile.Open(
            System.IO.Path.Combine(Path, "feed", $"{id}.{version}.nupkg"), System.IO.Compression.ZipArchiveMode.Update);
        foreach (var entry in package.Entries.Where(e => e.FullName.EndsWith(".dll", StringComparison.Ordinal)))
            entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    }

    public (int Code, string Log, string Errors) Run(string source)
    {
        var name = $"{Guid.NewGuid():N}.lsp";
        _folder.Write(name, "(define (say x) (.Append log x))\n" + source);
        Packages.TestCache.Value = Cache;
        try
        {
            return _folder.Run(System.IO.Path.Combine(Path, name));
        }
        finally
        {
            Packages.TestCache.Value = null;
        }
    }

    /// <summary>Runs a script in a process of its own, as the command line does.</summary>
    public Process Start(string source, params (string Name, string Value)[] environment) => Start("", source, environment);

    /// <summary>Runs a script written in a folder inside this one.</summary>
    public Process Start(string inside, string source, params (string Name, string Value)[] environment)
    {
        var script = _folder.Write(System.IO.Path.Combine(inside, $"{Guid.NewGuid():N}.lsp"), source);
        return Command(System.IO.Path.GetDirectoryName(script)!, [script], Cached(environment));
    }

    /// <summary>Writes a project in a folder inside this one and runs it, in a process of its own.</summary>
    public Process StartProject(
        string inside, string project, string main, params (string Name, string Value)[] environment)
    {
        _folder.Write(System.IO.Path.Combine(inside, "project.lsp"), project);
        _folder.Write(System.IO.Path.Combine(inside, "app.lsp"), main);
        var folder = System.IO.Path.Combine(Path, inside);
        return Command(folder, [folder], Cached(environment));
    }

    /// <summary>Runs lispish with these arguments in a folder inside this one, in a process of its own.</summary>
    public (int Code, string Output, string Errors) Lispish(
        string inside, string[] arguments, params (string Name, string Value)[] environment)
    {
        var folder = System.IO.Path.Combine(Path, inside);
        Directory.CreateDirectory(folder);
        return Finish(Command(folder, arguments, Cached(environment)));
    }

    public string Write(string name, string text) => _folder.Write(name, text);

    /// <summary>Runs lispish with these arguments in a folder, in a process of its own.</summary>
    public static (int Code, string Output, string Errors) LispishIn(string folder, params string[] arguments) =>
        Finish(Command(folder, arguments, []));

    // Those given come later, so a test may name another cache.
    private (string Name, string Value)[] Cached((string Name, string Value)[] environment) =>
        [("LISPISH_PACKAGE_CACHE", Cache), .. environment];

    private static Process Command(string folder, string[] arguments, (string Name, string Value)[] environment)
    {
        var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";
        var start = new ProcessStartInfo(host, [System.IO.Path.Combine(AppContext.BaseDirectory, "Lispish.dll"), .. arguments])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = folder
        };
        foreach (var (name, value) in environment) start.Environment[name] = value;
        return Process.Start(start)!;
    }

    public static (int Code, string Output, string Errors) Finish(Process process)
    {
        using (process)
        {
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return (process.ExitCode, output.Trim(), errors.Result.Trim());
        }
    }

    // The scripts have to be where nuget.config is.
    public void Dispose() => _folder.Dispose();
}

public class PackageTests(Feed feed) : IClassFixture<Feed>
{
    [PackageFact]
    public void Another_feed_does_not_take_over_the_cache_of_this_one()
    {
        using var other = new Feed();
        Assert.Equal((0, "", ""), feed.Run($"(package \"{feed.Words}\" \"1.0.0\")"));
        Assert.Equal((0, "", ""), Feed.Finish(feed.Start("own-cache", $"(package \"{feed.Words}\" \"2.0.0\")")));
        Assert.True(Directory.Exists(Path.Combine(feed.Path, "cache")));
        Assert.False(Directory.Exists(Path.Combine(other.Path, "cache")));
    }

    [PackageFact]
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

    [PackageFact]
    public void Asking_again_for_what_is_loaded_does_nothing() =>
        Assert.Equal((0, "hello", ""), feed.Run($"""
            (package "{feed.Words}" "1.0.0")
            (package "{feed.Words}" "1.0.0")
            (say {feed.Id}.Words:Hello)
            """));

    [PackageFact]
    public void Another_version_of_a_loaded_package_is_an_error()
    {
        var (code, _, errors) = feed.Run($"""
            (package "{feed.Words}" "1.0.0")
            (package "{feed.Words}" "2.0.0")
            """);
        Assert.Equal(1, code);
        Assert.Contains($"{feed.Words} 1.0.0 is already loaded", errors);
    }

    [PackageFact]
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
        Assert.Contains(":5:1", errors);
    }

    [PackageFact]
    public void A_newer_version_of_a_dependency_that_is_loaded_is_an_error()
    {
        var (code, _, errors) = Feed.Finish(feed.Start($"""
            (package "{feed.Greeter}" "1.0.0")
            (package "{feed.Words}" "1.1.0")
            """));
        Assert.Equal(1, code);
        Assert.Contains($"{feed.Words} 1.0.0 is already loaded", errors);
    }

    [PackageFact]
    public void The_same_version_written_another_way_is_the_same() =>
        Assert.Equal((0, "", ""), feed.Run($"""
            (package "{feed.Words}" "1.0.0")
            (package "{feed.Words}" "1.0")
            (package "{feed.Words}" "1.0.0.0")
            """));

    [PackageFact]
    public void A_package_that_needs_a_later_lispish_abstractions_is_refused()
    {
        var id = $"{feed.Id}.TooNew";
        feed.Pack("lispish.abstractions", "999.0.0", $$"""namespace {{feed.Id}}; public static class Later;""");
        feed.Pack(id, "1.0.0", $$"""namespace {{feed.Id}}; public static class TooNew;""",
            "<PackageReference Include=\"lispish.abstractions\" Version=\"999.0.0\" />");

        var (code, _, errors) = Feed.Finish(feed.Start($"(package \"{id}\" \"1.0.0\")"));

        Assert.Equal(1, code);
        Assert.Contains(
            $"{id} 1.0.0 needs lispish.abstractions 999.0.0, and this is Lispish {LispishVersion.Current}", errors);
    }

    // Lispish supplies that assembly itself, so which version a package was built against is no conflict.
    [PackageFact]
    public void Packages_built_against_different_earlier_versions_of_lispish_abstractions_load_together()
    {
        foreach (var version in new[] { "0.0.1", "0.0.2" })
        {
            feed.Pack("lispish.abstractions", version, $$"""namespace {{feed.Id}}; public static class Earlier;""");
            feed.Pack($"{feed.Id}.Built{version[^1]}", "1.0.0",
                $$"""namespace {{feed.Id}}; public static class Built{{version[^1]}} { public static string At => "{{version}}"; }""",
                $"<PackageReference Include=\"lispish.abstractions\" Version=\"{version}\" />");
        }

        Assert.Equal((0, "0.0.2", ""), Feed.Finish(feed.Start($"""
            (package "{feed.Id}.Built1" "1.0.0")
            (package "{feed.Id}.Built2" "1.0.0")
            (System.Console:WriteLine {feed.Id}.Built2:At)
            """)));
    }

    [PackageFact]
    public void A_floating_version_finds_what_was_published_since()
    {
        var id = $"{feed.Id}.Floating";
        var script = $"(package \"{id}\" \"1.*\")\n(System.Console:WriteLine {feed.Id}.Floating:Version)";
        string Source(string version) =>
            $$"""namespace {{feed.Id}}; public static class Floating { public static string Version => "{{version}}"; }""";

        // The two assemblies are the same size, and may well be stamped with the same time, as deterministic packages
        // are. Neither says that they differ, so here they are always given the same time.
        feed.Pack(id, "1.0.0", Source("1.0.0"));
        feed.Stamp(id, "1.0.0");
        Assert.Equal((0, "1.0.0", ""), Feed.Finish(feed.Start(script)));
        feed.Pack(id, "1.1.0", Source("1.1.0"));
        feed.Stamp(id, "1.1.0");
        Assert.Equal((0, "1.1.0", ""), Feed.Finish(feed.Start(script)));
    }

    [PackageFact]
    public void A_projects_packages_are_loaded_together_before_its_main_file() =>
        // Words 2.0.0, which the project asks for, and not the 1.0.0 that Greeter alone would bring.
        Assert.Equal((0, "howdy Ada", ""), Feed.Finish(feed.StartProject("project-app", $"""
            (project app
              (:lispish "{LispishVersion.Current}")
              (:packages ("{feed.Greeter}" "1.0.0") ("{feed.Words}" "2.0.0"))
              (:main "app.lsp"))
            """, $"(System.Console:WriteLine ({feed.Id}.Greeter:Greet \"Ada\"))")));

    [PackageFact]
    public void A_failure_that_is_not_about_the_packages_does_not_say_to_check_them()
    {
        var (code, _, errors) = Feed.Finish(feed.StartProject("project-no-sdk", $"""
            (project app
              (:lispish "{LispishVersion.Current}")
              (:packages ("{feed.Words}" "1.0.0"))
              (:main "app.lsp"))
            """, "",
            ("DOTNET_HOST_PATH", Path.Combine(feed.Path, "no-dotnet-here")),
            ("LISPISH_PACKAGE_CACHE", Path.Combine(feed.Path, "no-sdk-cache"))));

        Assert.Equal(1, code);
        Assert.Contains("there is no .NET SDK here", errors);
        Assert.Contains("Run lispish restore where the .NET SDK is installed", errors);
        Assert.DoesNotContain("Check each id and version", errors);
        Assert.DoesNotContain("package: ", errors);
    }

    [PackageFact]
    public void The_package_form_says_to_install_the_sdk_where_there_is_none()
    {
        var (code, _, errors) = Feed.Finish(feed.Start(SayHello,
            ("DOTNET_HOST_PATH", Path.Combine(feed.Path, "no-dotnet-here")),
            ("LISPISH_PACKAGE_CACHE", Path.Combine(feed.Path, "no-sdk-form-cache"))));

        Assert.Equal(1, code);
        Assert.Contains("error: Package could not be loaded", errors);
        Assert.Contains("needs the .NET SDK", errors);
        Assert.Contains("run lispish restore where the .NET SDK is", errors);
    }

    private string SayHello => $"(package \"{feed.Words}\" \"1.0.0\")\n(System.Console:WriteLine {feed.Id}.Words:Hello)";

    [PackageFact]
    public void The_cache_can_be_a_relative_path() =>
        Assert.Equal((0, "hello", ""),
            Feed.Finish(feed.Start(SayHello, ("LISPISH_PACKAGE_CACHE", "relative-cache"))));

    [PackageFact]
    public void Scripts_run_at_once_can_share_the_cache()
    {
        var cache = ("LISPISH_PACKAGE_CACHE", Path.Combine(feed.Path, "shared-cache"));
        var running = Enumerable.Range(0, 4).Select(_ => feed.Start(SayHello, cache)).ToArray();
        Assert.All(running.Select(Feed.Finish).ToArray(), result => Assert.Equal((0, "hello", ""), result));
    }

    [PackageFact]
    public void A_cache_that_cannot_be_written_is_an_error_a_program_can_catch()
    {
        var file = Path.Combine(feed.Path, "not-a-folder");
        File.WriteAllText(file, "");
        var script = $"""
            (try (package "{feed.Words}" "1.0.0")
              (catch System.Exception e (System.Console:WriteLine "caught")))
            """;
        // Only what Lispish reports itself can be caught by the REPL.
        var (_, output, errors) = Feed.Finish(feed.Start(
            $"(package \"{feed.Words}\" \"1.0.0\")", ("LISPISH_PACKAGE_CACHE", file)));
        Assert.Equal("", output);
        Assert.StartsWith("error: Package could not be loaded\n", errors);
        Assert.Equal((0, "caught", ""), Feed.Finish(feed.Start(script, ("LISPISH_PACKAGE_CACHE", file))));
    }

    [PackageFact]
    public void A_failure_of_the_sdk_is_reported_with_its_reason()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "uses a shell script");
        if (OperatingSystem.IsWindows()) return;

        var host = Path.Combine(feed.Path, "broken-dotnet");
        File.WriteAllText(host, "#!/bin/sh\necho 'No SDK here' >&2\nexit 1\n");
        File.SetUnixFileMode(host, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        // DOTNET_HOST_PATH is what the package loader runs; the script itself is run by the real host.
        var (_, _, errors) = Feed.Finish(feed.Start(SayHello,
            ("DOTNET_HOST_PATH", host), ("LISPISH_PACKAGE_CACHE", Path.Combine(feed.Path, "broken-cache"))));
        Assert.Contains("No SDK here", errors);
    }

    private string BrokenHost(string name, string script)
    {
        var host = Path.Combine(feed.Path, name);
        File.WriteAllText(host, script);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(host, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return host;
    }

    [PackageFact]
    public void An_sdk_that_never_finishes_is_stopped_and_reported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "uses a shell script");
        var host = BrokenHost("hung-dotnet", "#!/bin/sh\nsleep 60\n");
        var started = System.Diagnostics.Stopwatch.StartNew();
        var (_, _, errors) = Feed.Finish(feed.Start(SayHello, ("DOTNET_HOST_PATH", host),
            ("LISPISH_PACKAGE_TIMEOUT", "2"), ("LISPISH_PACKAGE_CACHE", Path.Combine(feed.Path, "hung-cache"))));
        Assert.Contains("timed out", errors);
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(40), $"took {started.Elapsed}");
    }

    [PackageFact]
    public void Changing_nuget_config_builds_again()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "uses a shell script");
        var inside = "own-config";
        Directory.CreateDirectory(Path.Combine(feed.Path, inside));
        var config = Path.Combine(feed.Path, inside, "nuget.config");
        string Config(string packages) => $"""
            <configuration>
              <config><add key="globalPackagesFolder" value="{packages}" /></config>
              <packageSources><clear /><add key="feed" value="../feed" /></packageSources>
            </configuration>
            """;
        var cache = ("LISPISH_PACKAGE_CACHE", Path.Combine(feed.Path, "config-cache"));
        File.WriteAllText(config, Config("packages-one"));
        Assert.Equal((0, "hello", ""), Feed.Finish(feed.Start(inside, SayHello, cache)));

        // Another source for the same package is another build, so the SDK is asked, and here it cannot answer.
        File.WriteAllText(config, Config("packages-two"));
        var host = BrokenHost("config-dotnet", "#!/bin/sh\necho 'asked again' >&2\nexit 1\n");
        var (_, _, errors) = Feed.Finish(feed.Start(inside, SayHello, cache, ("DOTNET_HOST_PATH", host)));
        Assert.Contains("asked again", errors);
    }

    [Theory]
    [InlineData("(package \"A\")", "package needs a version too")]
    [InlineData("(package 'A \"1.0\")", "a string that is not empty")]
    [InlineData("(package \"A\" \"\")", "a string that is not empty")]
    public void Errors(string source, string shown) => Assert.Contains(shown, feed.Run(source).Errors);
}
