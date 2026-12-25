namespace Lispish.Tests;

/// <summary><c>lispish restore</c>: the lock file, the folder it fills, and running a project from them.</summary>
public class RestoreTests(Feed feed) : IClassFixture<Feed>
{
    private const string Lock = "lispish.lock.json";

    private string Project(params (string Id, string Version)[] packages) => $"""
        (project app
          (:lispish "{LispishVersion.Current}")
          (:packages {string.Join(' ', packages.Select(p => $"(\"{p.Id}\" \"{p.Version}\")"))})
          (:main "app.lsp"))
        """;

    private string Make(string inside, string main, params (string Id, string Version)[] packages)
    {
        feed.Write($"{inside}/project.lsp", Project(packages));
        feed.Write($"{inside}/app.lsp", main);
        return Path.Combine(feed.Path, inside);
    }

    private string Greet => $"(System.Console:WriteLine ({feed.Id}.Greeter:Greet \"Ada\"))";

    private (string, string)[] NoSdk(string cache) =>
    [
        ("DOTNET_HOST_PATH", Path.Combine(feed.Path, "no-dotnet-here")),
        ("LISPISH_PACKAGE_CACHE", Path.Combine(feed.Path, cache))
    ];

    private (int Code, string Output, string Errors) Restore(string inside, params string[] options) =>
        feed.Lispish(inside, ["restore", .. options]);

    private (int Code, string Output, string Errors) Run(string inside, params (string, string)[] environment) =>
        feed.Lispish(inside, ["."], environment);

    [PackageFact]
    public void A_restored_project_runs_with_no_sdk_and_no_cache()
    {
        var folder = Make("offline", Greet, (feed.Greeter, "1.0.0"));
        var (code, output, errors) = Restore("offline");
        Assert.Equal((0, ""), (code, errors));
        Assert.Equal("Restored 2 packages into .lispish/packages, and locked them in lispish.lock.json.", output);
        var locked = File.ReadAllText(Path.Combine(folder, Lock));
        Assert.Contains($"\"{feed.Greeter}\"", locked);
        Assert.Contains($"\"{feed.Words}\"", locked);
        Assert.DoesNotContain(feed.Path, locked);
        // Nothing in the folder is of this machine alone.
        var made = Path.Combine(folder, ".lispish", "packages");
        Assert.DoesNotContain(Directory.GetFiles(made), f => f.EndsWith(".dev.json") || f.EndsWith(".pdb"));

        var cache = "offline-cache";
        Assert.Equal((0, "hello Ada", ""), Run("offline", NoSdk(cache)));
        Assert.False(Directory.Exists(Path.Combine(feed.Path, cache)));
    }

    [PackageFact]
    public void With_locked_it_says_the_lock_file_was_kept_to_and_tests_use_the_packages()
    {
        var folder = Make("tested", Greet, (feed.Greeter, "1.0.0"));
        feed.Write("tested/tests/greet.lsp", $"""
            (require lispish.testing :refer (deftest is))
            (deftest "greets" (is (= "hello Ada" ({feed.Id}.Greeter:Greet "Ada"))))
            """);
        Assert.Equal(0, Restore("tested").Code);
        var written = File.ReadAllText(Path.Combine(folder, Lock));

        var (code, output, errors) = Restore("tested", "--locked");
        Assert.Equal((0, ""), (code, errors));
        Assert.Equal("Restored 2 packages into .lispish/packages, as lispish.lock.json lists them.", output);
        Assert.Equal(written, File.ReadAllText(Path.Combine(folder, Lock)));

        var passed = (0, "1 test passed.", "");
        Assert.Equal(passed, feed.Lispish("tested", ["test"], NoSdk("tested-cache")));
        Assert.Equal(passed, feed.Lispish("tested", ["test", "tests/greet.lsp"], NoSdk("tested-cache")));
    }

    [PackageFact]
    public void A_package_form_for_a_restored_package_needs_no_sdk()
    {
        Make("forms", $"""
            (package "{feed.Greeter}" "1.0.0")
            (package "{feed.Words}" "1.0")
            {Greet}
            """, (feed.Greeter, "1.0.0"));
        Assert.Equal(0, Restore("forms").Code);
        Assert.Equal((0, "hello Ada", ""), Run("forms", NoSdk("forms-cache")));
    }

    [PackageFact]
    public void A_package_form_for_another_package_says_to_list_it_and_restore()
    {
        Make("unlisted", $"(package \"{feed.Greeter}\" \"1.0.0\")", (feed.Words, "1.0.0"));
        Assert.Equal(0, Restore("unlisted").Code);
        var (code, _, errors) = Run("unlisted", NoSdk("unlisted-cache"));
        Assert.Equal(1, code);
        Assert.Contains("restoring packages needs the .NET SDK, and there is none here", errors);
        Assert.Contains("List the package in :packages of a project.lsp", errors);
    }

    [PackageFact]
    public void Running_what_was_never_restored_says_to_restore_it()
    {
        Make("never", Greet, (feed.Greeter, "1.0.0"));
        var (code, _, errors) = Run("never", NoSdk("never-cache"));
        Assert.Equal(1, code);
        Assert.Contains("error: Packages could not be loaded", errors);
        Assert.Contains("the packages have not been restored, and there is no .NET SDK here", errors);
        Assert.Contains("Run lispish restore where the .NET SDK is installed", errors);
    }

    [PackageFact]
    public void A_changed_project_is_stale()
    {
        Make("changed", Greet, (feed.Greeter, "1.0.0"));
        Assert.Equal(0, Restore("changed").Code);
        feed.Write("changed/project.lsp", Project((feed.Greeter, "1.0.0"), (feed.Words, "2.0.0")));

        var (code, _, errors) = Run("changed", NoSdk("changed-cache"));
        Assert.Equal(1, code);
        Assert.Contains(":packages has changed since they were restored", errors);
        // With the SDK it is restored as it is run, and nothing in the project is written.
        var before = File.ReadAllText(Path.Combine(feed.Path, "changed", Lock));
        Assert.Equal((0, "howdy Ada", ""), Run("changed"));
        Assert.Equal(before, File.ReadAllText(Path.Combine(feed.Path, "changed", Lock)));
    }

    [PackageFact]
    public void A_changed_lock_file_is_stale()
    {
        var folder = Make("edited", Greet, (feed.Greeter, "1.0.0"));
        Assert.Equal(0, Restore("edited").Code);
        var file = Path.Combine(folder, Lock);
        var written = File.ReadAllText(file);
        // As git may check it out.
        File.WriteAllText(file, written.ReplaceLineEndings("\r\n"));
        Assert.Equal(0, Run("edited", NoSdk("edited-cache")).Code);

        File.WriteAllText(file, written + "\n\n");
        Assert.Contains("lispish.lock.json has changed since they were restored",
            Run("edited", NoSdk("edited-cache")).Errors);
        File.Delete(file);
        Assert.Contains("lispish.lock.json is missing", Run("edited", NoSdk("edited-cache")).Errors);
    }

    [PackageFact]
    public void The_lock_file_pins_what_a_floating_version_chose()
    {
        var id = $"{feed.Id}.Pinned";
        string Source(string version) =>
            $$"""namespace {{feed.Id}}; public static class Pinned { public static string Version => "{{version}}"; }""";
        feed.Pack(id, "1.0.0", Source("1.0.0"));
        var folder = Make("pinned", $"(System.Console:WriteLine {feed.Id}.Pinned:Version)", (id, "1.*"));
        Assert.Equal(0, Restore("pinned").Code);
        feed.Pack(id, "1.1.0", Source("1.1.0"));

        Assert.Equal(0, Restore("pinned").Code);
        Assert.Equal((0, "1.0.0", ""), Run("pinned", NoSdk("pinned-cache")));
        // A fresh clone has the lock file and no folder.
        Directory.Delete(Path.Combine(folder, ".lispish"), recursive: true);
        Assert.Equal((0, "1.0.0", ""), Run("pinned"));
        Assert.Equal((0, ""), (Restore("pinned", "--locked").Code, Restore("pinned", "--locked").Errors));
        Assert.Equal((0, "1.0.0", ""), Run("pinned", NoSdk("pinned-cache")));
    }

    [PackageFact]
    public void A_changed_project_updates_the_lock_file_unless_it_is_locked()
    {
        var folder = Make("update", Greet, (feed.Greeter, "1.0.0"));
        Assert.Equal(0, Restore("update").Code);
        var before = File.ReadAllText(Path.Combine(folder, Lock));
        feed.Write("update/project.lsp", Project((feed.Greeter, "1.0.0"), (feed.Words, "2.0.0")));

        var (code, output, errors) = Restore("update", "--locked");
        Assert.Equal((1, ""), (code, output));
        Assert.Contains("lispish.lock.json no longer matches :packages", errors);
        Assert.Contains("Run lispish restore without --locked", errors);
        Assert.Equal(before, File.ReadAllText(Path.Combine(folder, Lock)));

        Assert.Equal(0, Restore("update").Code);
        Assert.NotEqual(before, File.ReadAllText(Path.Combine(folder, Lock)));
        Assert.Equal((0, "howdy Ada", ""), Run("update", NoSdk("update-cache")));
    }

    [PackageFact]
    public void Locked_needs_a_lock_file()
    {
        var folder = Make("unlocked", Greet, (feed.Greeter, "1.0.0"));
        var (code, _, errors) = Restore("unlocked", "--locked");
        Assert.Equal(1, code);
        Assert.Contains("there is no lispish.lock.json to keep to", errors);
        Assert.False(File.Exists(Path.Combine(folder, Lock)));
    }

    [PackageFact]
    public void A_project_with_no_packages_has_nothing_to_restore()
    {
        var folder = Make("bare", "", (feed.Words, "1.0.0"));
        Assert.Equal(0, Restore("bare").Code);
        feed.Write("bare/project.lsp", $"(project app (:lispish \"{LispishVersion.Current}\") (:main \"app.lsp\"))");

        var (code, output, _) = Restore("bare");
        Assert.Equal((0, "The project lists no packages, so there is nothing to restore."), (code, output));
        Assert.False(File.Exists(Path.Combine(folder, Lock)));
        Assert.False(Directory.Exists(Path.Combine(folder, ".lispish", "packages")));
    }

    [PackageFact]
    public void A_runtime_with_no_sdk_says_what_to_do_not_what_dotnet_says()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "uses a shell script");
        if (OperatingSystem.IsWindows()) return;

        // As dotnet answers where only a runtime is installed.
        var host = Path.Combine(feed.Path, "runtime-only-dotnet");
        File.WriteAllText(host, "#!/bin/sh\n[ \"$1\" = --list-sdks ] && exit 0\necho 'No .NET SDKs were found.' >&2\nexit 145\n");
        File.SetUnixFileMode(host, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        feed.Write("runtime-only/app.lsp", $"(package \"{feed.Words}\" \"1.0.0\")");

        var (_, _, errors) = feed.Lispish("runtime-only", ["app.lsp"],
            ("DOTNET_HOST_PATH", host), ("LISPISH_PACKAGE_CACHE", Path.Combine(feed.Path, "runtime-only-cache")));
        Assert.DoesNotContain("SDKs were found", errors);
        Assert.Contains("restoring packages needs the .NET SDK, and there is none here", errors);
    }

    private static string Refers(string id, string version) => $"<PackageReference Include=\"{id}\" Version=\"{version}\" />";

    private string Versioned(string name, string version) =>
        $$"""namespace {{feed.Id}}; public static class {{name}} { public static string Version => "{{version}}"; }""";

    [PackageFact]
    public void A_later_package_form_keeps_the_versions_the_lock_file_chose()
    {
        var id = $"{feed.Id}.Kept";
        feed.Pack(id, "1.0.0", Versioned("Kept", "1.0.0"));
        var folder = Make("kept", $"""
            (package "{feed.Words}" "1.0.0")
            (System.Console:WriteLine {feed.Id}.Kept:Version)
            """, (id, "1.*"));
        Assert.Equal(0, Restore("kept").Code);
        feed.Pack(id, "1.1.0", Versioned("Kept", "1.1.0"));

        // From the folder, and then from the cache with the lock file's versions.
        Assert.Equal((0, "1.0.0", ""), Run("kept"));
        Directory.Delete(Path.Combine(folder, ".lispish"), recursive: true);
        Assert.Equal((0, "1.0.0", ""), Run("kept"));
    }

    [PackageFact]
    public void A_later_package_that_needs_a_newer_dependency_says_which_is_loaded()
    {
        var id = $"{feed.Id}.Newer";
        feed.Pack(id, "1.0.0", Versioned("Newer", "1.0.0"),
            $"<PackageReference Include=\"{feed.Words}\" Version=\"1.1.0\" />");
        Make("newer", $"(package \"{id}\" \"1.0.0\")", (feed.Greeter, "1.0.0"));
        Assert.Equal(0, Restore("newer").Code);

        var (code, _, errors) = Run("newer");
        Assert.Equal(1, code);
        Assert.Contains($"{feed.Words} 1.0.0 is already loaded, and 1.1.0 is needed", errors);
    }

    [PackageFact]
    public void A_restored_folder_that_is_loaded_is_not_loaded_again()
    {
        var folder = Make("again", "", (feed.Greeter, "1.0.0"));
        Assert.Equal(0, Restore("again").Code);
        var project = Lispish.Project.Read(Path.Combine(folder, "project.lsp"));
        var main = Lispish.Restore.Find(project).Main!;
        try
        {
            Packages.AddRestored(main, project.Listed);
            Directory.Delete(Path.Combine(folder, ".lispish"), recursive: true);
            Packages.AddRestored(main, project.Listed);
        }
        finally
        {
            Packages.Forget(feed.Id);
        }
    }

    [PackageFact]
    public void Restoring_needs_only_the_project_and_its_lock_file()
    {
        var folder = Make("layers", Greet, (feed.Greeter, "1.0.0"));
        Assert.Equal(0, Restore("layers").Code);
        File.Delete(Path.Combine(folder, "app.lsp"));

        var (code, _, errors) = Restore("layers", "--locked");
        Assert.Equal((0, ""), (code, errors));
        feed.Write("layers/app.lsp", Greet);
        Assert.Equal((0, "hello Ada", ""), Run("layers", NoSdk("layers-cache")));
    }

    [PackageFact]
    public void A_floating_version_or_a_range_that_the_loaded_dependency_satisfies_is_let_through()
    {
        feed.Write("satisfied/app.lsp", $"""
            (package "{feed.Greeter}" "1.0.0")
            (package "{feed.Words}" "1.*")
            (package "{feed.Words}" "[1.0.0]")
            (package "{feed.Words}" "[1.0,2.0)")
            (package "{feed.Words}" "*")
            (System.Console:WriteLine "through")
            (package "{feed.Words}" "2.*")
            """);
        var (code, output, errors) = feed.Lispish("satisfied", ["app.lsp"]);
        Assert.Equal((1, "through"), (code, output));
        Assert.Contains($"{feed.Words} 1.0.0 is already loaded", errors);
        Assert.Contains("app.lsp:7:1", errors);
    }

    [PackageFact]
    public void A_dependency_with_nothing_to_load_does_not_hold_back_another_version()
    {
        var meta = $"{feed.Id}.Meta";
        var whole = $"{feed.Id}.Whole";
        feed.Pack(meta, "1.0.0", "", Refers(feed.Words, "1.0.0"), "<IncludeBuildOutput>false</IncludeBuildOutput>");
        feed.Pack(meta, "2.0.0", "", Refers(feed.Words, "1.0.0"), "<IncludeBuildOutput>false</IncludeBuildOutput>");
        feed.Pack(whole, "1.0.0", Versioned("Whole", "1.0.0"),
            Refers(meta, "1.0.0"));
        feed.Write("meta/app.lsp", $"""
            (package "{whole}" "1.0.0")
            (package "{meta}" "2.0.0")
            (System.Console:WriteLine {feed.Id}.Whole:Version)
            """);
        Assert.Equal((0, "1.0.0", ""), feed.Lispish("meta", ["app.lsp"]));
    }

    [PackageFact]
    public void A_floating_version_that_the_lock_file_does_not_hold_is_looked_for_each_time()
    {
        var id = $"{feed.Id}.Unlocked";
        feed.Pack(id, "1.0.0", Versioned("Unlocked", "1.0.0"));
        Make("uncovered", $"(System.Console:WriteLine {feed.Id}.Unlocked:Version)", (feed.Words, "1.0.0"));
        Assert.Equal(0, Restore("uncovered").Code);
        // Added to the project since it was restored.
        feed.Write("uncovered/project.lsp", Project((feed.Words, "1.0.0"), (id, "1.*")));
        Assert.Equal((0, "1.0.0", ""), Run("uncovered"));
        feed.Pack(id, "1.1.0", Versioned("Unlocked", "1.1.0"));
        Assert.Equal((0, "1.1.0", ""), Run("uncovered"));
    }

    [PackageFact]
    public void Locked_keeps_the_lock_file_of_a_project_that_lists_nothing_now()
    {
        var folder = Make("emptied", "", (feed.Words, "1.0.0"));
        Assert.Equal(0, Restore("emptied").Code);
        feed.Write("emptied/project.lsp", $"(project app (:lispish \"{LispishVersion.Current}\") (:main \"app.lsp\"))");

        var (code, _, errors) = Restore("emptied", "--locked");
        Assert.Equal(1, code);
        Assert.Contains("lispish.lock.json no longer matches :packages", errors);
        Assert.True(File.Exists(Path.Combine(folder, Lock)));
    }

    [PackageFact]
    public void A_folder_that_cannot_be_replaced_says_to_stop_what_uses_it()
    {
        var folder = Make("held", "", (feed.Words, "1.0.0"));
        // A file where the folder goes, which cannot be moved over, as a folder in use cannot be on Windows.
        feed.Write("held/.lispish/packages", "");
        var (code, _, errors) = Restore("held");
        Assert.Equal(1, code);
        Assert.Contains(".lispish/packages could not be replaced", errors);
        Assert.Contains("Stop any program that is running from it", errors);
    }
}
