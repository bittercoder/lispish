namespace Lispish.Tests;

/// <summary><c>lispish upgrade</c> in a library's folder, which changes what its .csproj says of Lispish.</summary>
public sealed class UpgradeLibraryTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private static string Today => VersionRequirement.ForNewProject(LispishVersion.Current);

    private (int Code, string Output, string Errors) Upgrade(string? to = null)
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.Upgrade.Run(_folder.Path, to, output, errors);
        return (code, _folder.Said(output), _folder.Said(errors));
    }

    private string Csproj => File.ReadAllText(Path.Combine(_folder.Path, "Acme.Words.csproj"));

    private void Library(string body) => _folder.Write("Acme.Words.csproj",
        $"<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n{body}\n  </ItemGroup>\n</Project>\n");

    [Fact]
    public void Changes_what_a_library_says_of_Lispish_and_leaves_the_rest_as_it_is_written()
    {
        Library("""
                <AssemblyMetadata Include="Lispish"   Value="0.1" />
                <PackageReference Version="0.1.0" Include="Lispish.Abstractions" />
                <PackageReference Include="Other" Version="0.1.0" />
            """);
        var before = Csproj;

        var (code, output, errors) = Upgrade();

        Assert.Equal((0, ""), (code, errors));
        Assert.Equal(before
            .Replace("Value=\"0.1\"", $"Value=\"{Today}\"")
            .Replace("Version=\"0.1.0\" Include=\"Lispish", $"Version=\"{LispishVersion.Current}\" Include=\"Lispish"), Csproj);
        Assert.Equal(
            $"""
            Acme.Words.csproj: Lispish 0.1 is now {Today}.
            Acme.Words.csproj: lispish.abstractions 0.1.0 is now {LispishVersion.Current}.
            Next: lispish test, then lispish pack.
            """.ReplaceLineEndings("\n"), output);
    }

    // A program that hosts Lispish refers to it too, and is not to be packed or upgraded as a library.
    [Theory]
    [InlineData("<OutputType>Exe</OutputType>")]
    [InlineData("<IsPackable>false</IsPackable>")]
    public void A_csproj_of_a_program_that_refers_to_Lispish_is_not_a_library(string property)
    {
        _folder.Write("Host.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>{property}</PropertyGroup>
              <ItemGroup><PackageReference Include="Lispish.Abstractions" Version="0.1.0" /></ItemGroup>
            </Project>
            """);

        Assert.Null(Lispish.Library.Find(_folder.Path, "check"));
    }

    [Fact]
    public void Says_so_where_there_is_nothing_to_change()
    {
        Library($"    <AssemblyMetadata Include=\"Lispish\" Value=\"{Today}\" />");

        Assert.Equal((0, $"Acme.Words.csproj already asks for Lispish {Today}.\nNext: lispish test, then lispish pack.", ""),
            Upgrade());
    }

    [Fact]
    public void A_version_that_cannot_be_run_changes_nothing()
    {
        Library("    <AssemblyMetadata Include=\"Lispish\" Value=\"0.1\" />");
        var before = Csproj;

        var (code, _, errors) = Upgrade("9.0");

        Assert.Equal(1, code);
        Assert.Contains("cannot run a project for Lispish 9.0", errors);
        Assert.Equal(before, Csproj);
    }
}
