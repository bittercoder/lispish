namespace Lispish.Tests;

/// <summary>What is said about strict mode now that a file is strict without asking.</summary>
public sealed class StrictFollowUpTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private (int Code, string Output, string Errors) Run()
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Check.Run(_folder.Path, output, errors);
        return (code, _folder.Said(output), _folder.Said(errors));
    }

    private const string Untyped = "(defn double [n] (* n 2))\n(defn half [n] (/ n 2))\n";

    private void Library(string metadata = "") => _folder.Write("Acme.Words.csproj",
        $"<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <AssemblyMetadata Include=\"Lispish\" Value=\"0.9\" />\n{metadata}\n  </ItemGroup>\n</Project>\n");

    private static string Language(string value) => $"    <AssemblyMetadata Include=\"Lispish.Language\" Value=\"{value}\" />";

    [Theory]
    [InlineData("app.lsp", "(language :types :loose) at the top of a file.")]
    [InlineData("project.lsp", "(:language :types :loose) in project.lsp.")]
    [InlineData("Acme.Words.csproj", "<AssemblyMetadata Include=\"Lispish.Language\" Value=\":types :loose\" /> in Acme.Words.csproj.")]
    public void The_summary_says_once_how_to_turn_strict_mode_off(string where, string how)
    {
        _folder.Write("app.lsp", Untyped);
        if (where == "project.lsp") _folder.Write("project.lsp", $"(project p (:lispish \"{VersionRequirement.ForNewProject(LispishVersion.Current)}\") (:main \"app.lsp\"))");
        if (where == "Acme.Words.csproj") Library();

        var (_, output, _) = Run();

        Assert.Single(output.Split('\n'), line => line.Contains("turn strict mode off"));
        Assert.Contains(how, output);
    }

    [Fact]
    public void Nothing_is_said_of_strict_mode_where_it_reported_nothing()
    {
        _folder.Write("app.lsp", "(printline missing)\n");

        var (_, output, _) = Run();

        Assert.DoesNotContain("strict", output);
    }

    [Theory]
    [InlineData("(define (add a b) (+ a b))")]
    [InlineData("(define add (lambda (a b) (+ a b)))")]
    [InlineData("(define-async (add a b) (+ a b))")]
    public void An_old_form_has_no_strict_reports_on_top_of_its_own(string code)
    {
        _folder.Write("app.lsp", code + "\n");

        var (_, output, errors) = Run();

        Assert.DoesNotContain("unknown", errors);
        Assert.DoesNotContain("strict", output);
        Assert.Contains("Old form", errors);
    }

    [Theory]
    [InlineData("acme/words.lsp")]
    [InlineData("tests/words.lsp")]
    public void A_library_says_for_every_file_how_types_are_judged(string file)
    {
        Library(Language(":types :loose"));
        _folder.Write(file, Untyped);

        Assert.Equal((0, "Checked 1 file: no problems.", ""), Run());
    }

    [Fact]
    public void A_file_of_a_library_says_otherwise_for_itself()
    {
        Library(Language(":types :loose"));
        _folder.Write("words.lsp", "(language :types :strict)\n" + Untyped);

        Assert.Equal(1, Run().Code);
    }

    [Theory]
    [InlineData(":types :lose", "is :strict or :loose, not :lose")]
    [InlineData(":tpes :loose", "has no setting :tpes")]
    [InlineData("", "needs a setting")]
    public void A_wrong_setting_of_a_library_is_warned_of(string value, string said)
    {
        Library(Language(value));

        var (code, output, errors) = Run();

        Assert.Equal((1, "Checked 0 files: 1 warning."), (code, output));
        Assert.Contains("Wrong language setting", errors);
        Assert.Contains(said, errors);
        Assert.Contains("Acme.Words.csproj:4:", errors);
    }
}
