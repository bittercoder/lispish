using Lispish.LanguageServer;

namespace Lispish.Tests;

/// <summary>What the editor makes of a library's folder, as dotnet itself builds it.</summary>
public class LibraryEditorTests(Feed feed) : IClassFixture<Feed>
{
    private static string Framework => $"net{System.Environment.Version.Major}.0";

    private void Extension(string folder, string id, string adds, string references = "")
    {
        feed.AddAbstractions();
        feed.Write($"{folder}/{id}.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>{Framework}</TargetFramework><Version>1.0.0</Version></PropertyGroup>
              <ItemGroup>
                <AssemblyMetadata Include="Lispish" Value="0.6" />
                <PackageReference Include="lispish.abstractions" Version="{LispishVersion.Current}" />
                {references}
              </ItemGroup>
            </Project>
            """);
        feed.Write($"{folder}/Adds.cs", $$"""
            using Lispish;
            [assembly: LispishExtension(typeof({{id}}.Adds), "{{adds}}")]
            namespace {{id}};
            public sealed class Adds : ILispishExtension
            {
                public string Name => "{{id}}";
                public void Register(LispishRegistrar lispish) =>
                    lispish.Function("{{adds}}", args => args[0], "value", "Returns it.");
            }
            """);
    }

    private string[] Said(string folder, string text)
    {
        feed.Write($"{folder}/tests/uses.lsp", text);
        var server = Server.ForCheck(() => new Evaluator());
        server.ReadBuiltLibraries();
        return [.. server.Check(Path.Combine(feed.Path, folder, "tests", "uses.lsp")).Findings.Select(f => f.Message)];
    }

    [PackageFact]
    public void The_names_are_known_once_it_is_built()
    {
        Extension("Sound", $"{feed.Id}.Sound", "hum");
        const string Text = "(hum 1)\n(hmu 1)";
        Assert.Empty(Said("Sound", Text));

        Assert.Equal(1, feed.Lispish("Sound", ["check"]).Code);

        Assert.Equal(["'hmu' is not defined"], Said("Sound", Text));
    }

    [PackageTheory]
    [InlineData("Package")]
    [InlineData("Project")]
    public void The_names_of_what_it_refers_to_are_known(string kind)
    {
        var other = $"{feed.Id}.{kind}Other";
        Extension($"{kind}Other", other, "whistle");
        // A referred project becomes a dependency of the package, which has to be in a feed for check to restore.
        Assert.Equal(0, feed.Lispish($"{kind}Other", ["pack", "-o", Path.Combine(feed.Path, "feed")]).Code);
        Extension($"{kind}User", $"{feed.Id}.{kind}User", "tap", kind == "Package"
            ? $"<PackageReference Include=\"{other}\" Version=\"1.0.0\" />"
            : $"<ProjectReference Include=\"../{kind}Other/{other}.csproj\" />");

        Assert.Equal((0, "Checked 0 files: no problems.", ""), feed.Lispish($"{kind}User", ["check"]));

        Assert.Equal(["'hmu' is not defined"], Said($"{kind}User", "(tap 1)\n(whistle 1)\n(hmu 1)"));
    }

    // Each moves what is built, or renames it, in a way that only MSBuild can work out.
    [PackageTheory]
    [InlineData("Renamed", "<AssemblyName>Acme.$(MSBuildProjectName)</AssemblyName>")]
    [InlineData("Artifacts", "<UseArtifactsOutput>true</UseArtifactsOutput>")]
    [InlineData("Moved", "<OutputPath>out/$(Configuration)/</OutputPath>")]
    public void The_build_is_found_wherever_the_project_puts_it(string folder, string property)
    {
        Extension(folder, $"{feed.Id}.{folder}", "hum");
        feed.Write($"{folder}/Directory.Build.props", $"<Project><PropertyGroup>{property}</PropertyGroup></Project>");

        Assert.Equal((0, "Checked 0 files: no problems.", ""), feed.Lispish(folder, ["check"]));

        Assert.Equal(["'hmu' is not defined"], Said(folder, "(hum 1)\n(hmu 1)"));
    }

    // Check builds the library that it is asked about. One that is further down it neither builds nor reads.
    [Fact]
    public void Check_of_a_folder_above_a_library_reports_its_unknown_names()
    {
        using var folder = new ScriptFolder();
        folder.Write("acme/acme.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <AssemblyMetadata Include="Lispish" Value="0.6" />
                <PackageReference Include="lispish.abstractions" Version="0.6.0" />
              </ItemGroup>
            </Project>
            """);
        folder.Write("acme/tests/uses.lsp", "(shout 1)");

        var found = Check.Look(folder.Path, TextWriter.Null);

        Assert.Equal("'shout' is not defined", Assert.Single(found.Messages).Message);
    }
}
