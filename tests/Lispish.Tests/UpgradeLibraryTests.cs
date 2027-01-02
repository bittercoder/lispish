namespace Lispish.Tests;

/// <summary><c>lispish upgrade</c> in a library's folder, which changes what its .csproj says of Lispish.</summary>
public sealed class UpgradeLibraryTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private static string Today => VersionRequirement.ForNewProject(LispishVersion.Current);

    private (int Code, string Output, string Errors) Upgrade(string? to = null, string? running = null)
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.Upgrade.Run(_folder.Path, to, output, errors, running: running);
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

        var (code, output, errors) = Upgrade(running: "0.5.3");

        Assert.Equal((0, ""), (code, errors));
        Assert.Equal(before
            .Replace("Value=\"0.1\"", "Value=\"0.5\"")
            .Replace("Version=\"0.1.0\" Include=\"Lispish", "Version=\"0.5.0\" Include=\"Lispish"), Csproj);
        Assert.Equal(
            """
            Acme.Words.csproj: Lispish 0.1 is now 0.5.
            Acme.Words.csproj: lispish.abstractions 0.1.0 is now 0.5.0.
            Next: lispish test, then lispish pack.
            """.ReplaceLineEndings("\n"), output);
    }

    [Theory]
    [InlineData("0.5", "0.6.0", true)]
    [InlineData("0.5", "0.5.3", false)]
    [InlineData("0.6", "0.7.0", false)]
    public void Says_that_the_syntax_changed_on_the_way_to_0_6(string from, string running, bool said)
    {
        Library($"    <AssemblyMetadata Include=\"Lispish\" Value=\"{from}\" />");

        var output = Upgrade(running: running).Output;

        Assert.Equal(said, output.Contains("The syntax changed in Lispish 0.6"));
    }

    // The library's own file may already be right, and a file above it still name the old one.
    [Fact]
    public void Says_that_the_syntax_changed_for_a_version_it_only_lists()
    {
        Library("    <AssemblyMetadata Include=\"Lispish\" Value=\"0.6\" />");
        _folder.Write("Directory.Packages.props",
            "<Project><ItemGroup><PackageVersion Include=\"lispish.abstractions\" Version=\"0.5.0\" /></ItemGroup></Project>");

        var output = Upgrade(running: "0.6.0").Output;

        Assert.Contains("Directory.Packages.props: lispish.abstractions 0.5.0", output);
        Assert.Contains("The syntax changed in Lispish 0.6", output);
    }

    [Theory]
    [InlineData("0.7", "0.8.0", true)]
    [InlineData("0.8", "0.9.0", false)]
    public void Says_what_broke_on_the_way_to_0_8(string from, string running, bool said)
    {
        Library($"    <AssemblyMetadata Include=\"Lispish\" Value=\"{from}\" />");

        var output = Upgrade(running: running).Output;

        Assert.Equal(said, output.Contains("upgrading.html#from-07"));
    }

    private const string Kept = "<AssemblyMetadata Include=\"LispishLanguage\" Value=\":types :loose\" />";

    [Theory]
    [InlineData("0.8", "0.9.0", true)]
    [InlineData("0.9", "0.9.1", false)]
    public void Keeps_a_library_from_before_strict_mode_was_the_default_loose(string from, string running, bool added)
    {
        Library($"    <AssemblyMetadata Include=\"Lispish\" Value=\"{from}\" />");

        var output = Upgrade(running: running).Output;

        Assert.Equal(added, Csproj.Contains($"\n    {Kept}\n"));
        Assert.Equal(added, output.Contains($"Acme.Words.csproj: added {Kept}"));
    }

    [Theory]
    [InlineData("  <ItemGroup><AssemblyMetadata Include='Lispish' Value='0.8' /></ItemGroup>")]
    [InlineData("  <ItemGroup>\n    <AssemblyMetadata Include=\"Lispish\" Value=\"0.8\"></AssemblyMetadata>\n  </ItemGroup>")]
    [InlineData("  <!--\n    <AssemblyMetadata Include=\"Lispish\" Value=\"0.7\" />\n  -->\n"
                + "  <ItemGroup>\n    <AssemblyMetadata Include=\"Lispish\"\n      Value=\"0.8\" />\n  </ItemGroup>")]
    public void Adds_the_setting_however_the_marker_is_written(string body)
    {
        _folder.Write("Acme.Words.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\">\n{body}\n</Project>\n");

        Upgrade(running: "0.9.0");

        var added = LibraryCheck.Load(Path.Combine(_folder.Path, "Acme.Words.csproj"))!;
        Assert.NotNull(Lispish.Library.LanguageOf(added));
    }

    [Fact]
    public void Leaves_a_library_that_says_how_types_are_judged()
    {
        Library("    <AssemblyMetadata Include=\"Lispish\" Value=\"0.8\" />\n"
                + "    <AssemblyMetadata Include=\"LispishLanguage\" Value=\":types :strict\" />");

        Upgrade(running: "0.9.0");

        Assert.DoesNotContain(":loose", Csproj);
    }

    private const string Marker = "    <AssemblyMetadata Include=\"Lispish\" Value=\"0.4\" />\n";

    // Only what the templates write marks a library.
    [Fact]
    public void A_csproj_that_only_refers_to_Lispish_is_not_a_library()
    {
        Library("    <PackageReference Include=\"Lispish.Abstractions\" Version=\"0.1.0\" />");

        Assert.Null(Lispish.Library.Find(_folder.Path, "check"));
    }

    [Theory]
    [InlineData("<PackageReference Include=\"lispish.abstractions\"><Version>0.1.0</Version></PackageReference>", "0.1.0")]
    [InlineData("<PackageReference Include='lispish.abstractions' Version='0.1.0' />", "0.1.0")]
    public void Changes_a_version_however_it_is_written(string reference, string old)
    {
        Library(Marker + reference);
        var before = Csproj;

        var (code, output, errors) = Upgrade(running: "0.4.2");

        Assert.Equal((0, ""), (code, errors));
        Assert.Equal(before.Replace(old, "0.4.0"), Csproj);
        Assert.Contains($"lispish.abstractions {old} is now 0.4.0.", output);
    }

    [Fact]
    public void Leaves_what_is_commented_out()
    {
        Library(Marker + "    <!-- <PackageReference Include=\"lispish.abstractions\" Version=\"0.1.0\" /> -->");
        var before = Csproj;

        Upgrade(running: "0.4.0");

        Assert.Equal(before, Csproj);
    }

    [Theory]
    [InlineData("<PackageReference Include=\"lispish.abstractions\" Version=\"$(Abstractions)\" />", "is written $(Abstractions)")]
    [InlineData("<PackageReference Include=\"lispish.abstractions\" />", "has no version here")]
    public void Says_what_it_could_not_change(string reference, string said)
    {
        Library(Marker + reference);

        var (code, output, _) = Upgrade();

        Assert.Equal(0, code);
        Assert.Contains("Change these too:", output);
        Assert.Contains($"Acme.Words.csproj: lispish.abstractions {said}", output);
        Assert.DoesNotContain("already asks", output);
    }

    [Fact]
    public void Says_of_a_file_above_that_names_the_abstractions()
    {
        Library(Marker);
        _folder.Write("Directory.Packages.props",
            "<Project><ItemGroup><PackageVersion Include=\"lispish.abstractions\" Version=\"0.1.0\" /></ItemGroup></Project>");

        Assert.Contains("Directory.Packages.props: lispish.abstractions 0.1.0", Upgrade().Output);
    }

    // Else the package would need a later Lispish than the version that was asked for.
    [Fact]
    public void An_earlier_version_is_what_is_written_for_the_abstractions_too()
    {
        Library(Marker + "<PackageReference Include=\"lispish.abstractions\" Version=\"0.4.2\" />");

        Upgrade("0.4.1", running: "0.4.2");

        Assert.Contains("Version=\"0.4.1\"", Csproj);
    }

    // Building is what tells the names that C# adds, and costs too much to do for nothing.
    [Theory]
    [InlineData("", false)]
    [InlineData("<PackageReference Include=\"Some.Analyzers\" Version=\"1.0.0\" PrivateAssets=\"all\" />", false)]
    [InlineData("<PackageReference Include=\"Some.Analyzers\" Version=\"1.0.0\"><PrivateAssets>All</PrivateAssets></PackageReference>", false)]
    [InlineData("<PackageReference Include=\"lispish.abstractions\" Version=\"0.4.0\" PrivateAssets=\"all\" />", true)]
    [InlineData("<PackageReference Include=\"Acme.Words\" Version=\"1.0.0\" />", true)]
    [InlineData("<ProjectReference Include=\"../Words/Words.csproj\" />", true)]
    public void Only_a_reference_that_can_add_names_needs_a_build(string reference, bool needed)
    {
        Library(Marker + reference);

        Assert.Equal(needed, Lispish.Library.Find(_folder.Path, "check")!.HasReferences);
    }

    // Neither is found from a file that is outside the repository that the file is in.
    [Fact]
    public void A_library_is_looked_for_no_further_than_the_repository()
    {
        Library(Marker);
        _folder.Write("repository/.git/config", "");
        _folder.Write("repository/scripts/a.lsp", "");

        Assert.Null(Lispish.Library.Above(Path.Combine(_folder.Path, "repository", "scripts"), "test"));
    }

    [Fact]
    public void A_folder_that_cannot_be_listed_is_passed_over()
    {
        if (OperatingSystem.IsWindows()) return;
        Library(Marker);
        var closed = Directory.CreateDirectory(Path.Combine(_folder.Path, "closed", "open")).Parent!.FullName;
        var mode = File.GetUnixFileMode(closed);
        File.SetUnixFileMode(closed, UnixFileMode.UserExecute);
        try
        {
            Assert.NotNull(Lispish.Library.Above(Path.Combine(closed, "open"), "test"));
        }
        finally
        {
            File.SetUnixFileMode(closed, mode);
        }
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
