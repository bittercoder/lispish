namespace Lispish.Tests;

/// <summary>A library's own folder: what <c>lispish test</c>, <c>check</c> and <c>pack</c> do there.</summary>
public class LibraryFolderTests(Feed feed) : IClassFixture<Feed>
{
    // Module names are in lower case, whatever case the package's id has.
    private string Prefix => feed.Id.ToLowerInvariant();

    private static string Framework => $"net{System.Environment.Version.Major}.0";

    // Writes a library in a folder of its own, with a test of its module.
    private string Library(string suffix, string references = "", string module = "(define (name) \"Ada\")",
        string test = "(is (= \"Ada\" (name)))")
    {
        var lower = suffix.ToLowerInvariant();
        feed.Write($"{suffix}/{feed.Id}.{suffix}.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>{Framework}</TargetFramework><Version>1.0.0</Version></PropertyGroup>
              <ItemGroup>
                <EmbeddedResource Include="{Prefix}\**\*.lsp" WithCulture="false"
                                  LogicalName="lispish/{Prefix}/%(RecursiveDir)%(Filename).lsp" />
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
            "(define (name) (shouted \"Ada\"))", "(is (= \"ADA\" (name)))");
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
