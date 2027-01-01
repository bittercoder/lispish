namespace Lispish.Tests;

/// <summary>A library's own folder: what <c>lispish test</c>, <c>check</c> and <c>pack</c> do there.</summary>
[LooseByDefault]
public class LibraryFolderTests(Feed feed) : IClassFixture<Feed>
{
    // Module names are in lower case, whatever case the package's id has.
    private string Prefix => feed.Id.ToLowerInvariant();

    private static string Framework => $"net{System.Environment.Version.Major}.0";

    // Writes a library in a folder of its own, with a test of its module.
    private string Library(string suffix, string references = "", string module = "(defn name [] \"Ada\")",
        string test = "(is (= \"Ada\" (name)))")
    {
        var lower = suffix.ToLowerInvariant();
        feed.Write($"{suffix}/{feed.Id}.{suffix}.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>{Framework}</TargetFramework><Version>1.0.0</Version></PropertyGroup>
              <ItemGroup>
                <EmbeddedResource Include="{Prefix}\**\*.lsp" WithCulture="false"
                                  LogicalName="lispish/{Prefix}/%(RecursiveDir)%(Filename).lsp" />
                <AssemblyMetadata Include="Lispish" Value="0.6" />
                {references}
              </ItemGroup>
            </Project>
            """);
        feed.Write($"{suffix}/{Prefix}/{lower}.lsp", $"(module {Prefix}.{lower} (export name)) {module}");
        feed.Write($"{suffix}/tests/{lower}.lsp", $"""
            (require lispish.testing :refer (deftest is))
            (require {Prefix}.{lower} :refer (name))
            (deftest "names" {test})
            """);
        return suffix;
    }

    private string Extension(string suffix)
    {
        feed.AddAbstractions();
        Library(suffix,
            $"<PackageReference Include=\"lispish.abstractions\" Version=\"{LispishVersion.Current}\" />",
            "(defn name [] :returns String (expect String (shouted \"Ada\")))", "(is (= \"ADA\" (name)))");
        feed.Write($"{suffix}/Shouting.cs", $$"""
            using Lispish;
            [assembly: LispishExtension(typeof({{feed.Id}}.{{suffix}}), "shouted")]
            namespace {{feed.Id}};
            public sealed class {{suffix}} : ILispishExtension
            {
                public string Name => "{{feed.Id}}.{{suffix}}";
                public void Register(LispishRegistrar lispish) => lispish.Function("shouted",
                    args => new StringValue(((StringValue)args[0]).Value.ToUpperInvariant()), "name", "Shouts.");
            }
            """);
        return suffix;
    }

    // As lispish new makes it, but for the framework, as the feed has no other source of reference packs.
    [PackageTheory]
    [InlineData("library", "Pure", "1 test passed.")]
    [InlineData("extension", "Sharp", "2 tests passed.")]
    public void A_new_library_passes_its_tests_as_it_is_made(string kind, string suffix, string passed)
    {
        feed.AddAbstractions();
        var name = $"{feed.Id}.{suffix}";
        var errors = new StringWriter();
        Assert.Equal(0, Lispish.New.Run(kind, Path.Combine(feed.Path, name), new StringWriter(), errors));
        var csproj = Path.Combine(feed.Path, name, $"{name}.csproj");
        File.WriteAllText(csproj, File.ReadAllText(csproj).Replace("net10.0", Framework));

        Assert.Equal((0, passed, ""), feed.Lispish(name, ["test"]));
        Assert.Equal((0, "Checked 2 files: no problems.", ""), feed.Lispish(name, ["check"]));
    }

    // New library, test, pack, add the package to a new app, require it and run.
    [PackageTheory]
    [InlineData("library", "Sent", "Hello, Ada!")]
    [InlineData("extension", "Yelled", "Hello, ADA!")]
    public void A_packed_library_is_used_by_a_new_app(string kind, string suffix, string said)
    {
        feed.AddAbstractions();
        var name = $"{feed.Id}.{suffix}";
        var module = name.ToLowerInvariant();
        Assert.Equal(0, Lispish.New.Run(kind, Path.Combine(feed.Path, name), new StringWriter(), new StringWriter()));
        var csproj = Path.Combine(feed.Path, name, $"{name}.csproj");
        File.WriteAllText(csproj, File.ReadAllText(csproj).Replace("net10.0", Framework));

        // Into the feed, as into a folder that an app's nuget.config names.
        var (code, output, errors) = feed.Lispish(name, ["pack", "-o", Path.Combine(feed.Path, "feed")]);
        Assert.Equal((0, ""), (code, errors));
        Assert.Contains($"{name}.0.1.0.nupkg", output);
        Assert.True(File.Exists(Path.Combine(feed.Path, "feed", $"{name}.0.1.0.nupkg")));

        var app = $"{suffix}App";
        feed.Write($"{app}/project.lsp", $"""
            (project app (:lispish "{LispishVersion.Current}") (:packages ("{name}" "0.1.0")) (:main "app.lsp"))
            """);
        feed.Write($"{app}/app.lsp", $"(require {module} :as g) (println (g/greeting \"Ada\"))");
        Assert.Equal((0, said, ""), feed.Lispish(app, ["."]));
    }

    [PackageFact]
    public void Nothing_is_packed_where_a_test_fails()
    {
        Library("Broken", test: "(is (= \"Bea\" (name)))");
        var (code, _, errors) = feed.Lispish("Broken", ["pack"]);
        Assert.Equal(1, code);
        Assert.Contains("failed: tests/broken.lsp: names", errors);
        Assert.Contains("Nothing was packed", errors);
        Assert.False(Directory.Exists(Path.Combine(feed.Path, "Broken", "bin", "pack")));
    }

    // Test finds the module in the folder, but an app would only have what is in the package.
    [PackageFact]
    public void Nothing_is_packed_where_a_module_is_not_in_the_package()
    {
        Library("Partly");
        feed.Write($"Partly/{Prefix}/partly/extra.txt", "");
        feed.Write($"Partly/extra/more.lsp", $"(module {Prefix}.partly.more (export))");
        var (code, _, errors) = feed.Lispish("Partly", ["pack"]);
        Assert.Equal(1, code);
        Assert.Contains("extra/more.lsp:1:9", errors);
        Assert.Contains("the package does not hold this module", errors);
        Assert.Contains($"Embed it as lispish/{Prefix.Replace('.', '/')}/partly/more.lsp", errors);
    }

    [PackageFact]
    public void A_library_of_csharp_alone_is_checked_and_packed()
    {
        Extension("Bare");
        Directory.Delete(Path.Combine(feed.Path, "Bare", Prefix), recursive: true);
        Directory.Delete(Path.Combine(feed.Path, "Bare", "tests"), recursive: true);

        Assert.Equal((0, "Checked 0 files: no problems.", ""), feed.Lispish("Bare", ["check"]));
        var (code, _, errors) = feed.Lispish("Bare", ["pack"]);
        Assert.Equal((0, ""), (code, errors));
    }

    // What is referred to can be said in more places than the .csproj.
    [PackageFact]
    public void Check_knows_the_names_of_csharp_that_is_referred_to_from_above()
    {
        Extension("Above");
        var csproj = Path.Combine(feed.Path, "Above", $"{feed.Id}.Above.csproj");
        var reference = $"<PackageReference Include=\"lispish.abstractions\" Version=\"{LispishVersion.Current}\" />";
        File.WriteAllText(csproj, File.ReadAllText(csproj).Replace(reference, ""));
        feed.Write("Above/Directory.Build.props", $"<Project><ItemGroup>{reference}</ItemGroup></Project>");

        Assert.Equal((0, "Checked 2 files: no problems.", ""), feed.Lispish("Above", ["check"]));
    }

    // Else every test run would build twice, the second time for what the process has already.
    [PackageFact]
    public void The_abstractions_that_a_library_depends_on_are_not_restored_again()
    {
        Extension("Once");
        var cache = Path.Combine(feed.Path, "once-cache");

        Assert.Equal(0, feed.Lispish("Once", ["test"], ("LISPISH_PACKAGE_CACHE", cache)).Code);

        Assert.Empty(Directory.GetFiles(cache, "Packages.csproj", SearchOption.AllDirectories));
    }

    [PackageFact]
    public void Tests_with_no_deftest_do_not_stop_a_pack()
    {
        Library("Helped");
        File.Delete(Path.Combine(feed.Path, "Helped", "tests", "helped.lsp"));
        feed.Write("Helped/tests/helper.lsp", "(defn help [] 1)");

        var (code, output, errors) = feed.Lispish("Helped", ["pack"]);

        Assert.Equal((0, ""), (code, errors));
        Assert.Contains("There are no tests to run: no file in tests/ has a deftest.", output);
    }

    [PackageFact]
    public void Test_runs_the_tests_of_a_library()
    {
        Assert.Equal((0, "1 test passed.", ""), feed.Lispish(Library("Plain"), ["test"]));
        Assert.Equal((0, "1 test passed.", ""), feed.Lispish("Plain", ["test", "tests/plain.lsp"]));
    }

    [PackageFact]
    public void Test_gives_a_library_s_tests_what_its_csharp_adds() =>
        Assert.Equal((0, "1 test passed.", ""), feed.Lispish(Extension("Loud"), ["test"]));
}
