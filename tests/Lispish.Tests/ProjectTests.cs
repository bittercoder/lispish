namespace Lispish.Tests;

/// <summary>project.lsp: what <c>lispish</c> does when it is given a project.</summary>
[TestClass(DisableParallelization = true)]
public sealed class ProjectTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private static string Built => LispishVersion.Current;
    private static string Today => VersionRequirement.ForNewProject(Built);

    private void Write(string project, string main = "(say \"ran\")")
    {
        _folder.Write("project.lsp", project);
        _folder.Write("src/app.lsp", main);
    }

    private static string Project(string version) => $"""
        (project todo
          (:lispish "{version}")
          (:main "src/app.lsp"))
        """;

    private (int Code, string Log, string Errors) Run(string path = "", params string[] args)
    {
        var errors = new StringWriter();
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(define log (new System.Text.StringBuilder)) (define (say x) (.Append log x))");
        var code = Script.Run(Path.Combine(_folder.Path, path), args, errors, evaluator);
        return (code, ((StringValue)evaluator.EvalAll("(.ToString log)")).Value, errors.ToString().ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("project.lsp")]
    public void A_folder_or_its_project_file_runs_the_main_file(string path)
    {
        Write(Project(Today));
        Assert.Equal((0, "ran", ""), Run(path));
    }

    [Fact]
    public void The_arguments_are_passed_on()
    {
        Write(Project(Today), "(doseq (a *args*) (say a))");
        Assert.Equal((0, "xy", ""), Run("", "x", "y"));
    }

    [Fact]
    public void Paths_in_the_main_file_are_still_relative_to_it()
    {
        Write(Project(Today), "(load \"other.lsp\")");
        _folder.Write("src/other.lsp", "(say \"other\")");
        Assert.Equal((0, "other", ""), Run());
    }

    [Fact]
    public void An_older_runtime_refuses_a_newer_project_and_names_both_versions()
    {
        Write(Project("99.2"));
        var (code, log, errors) = Run();
        Assert.Equal((1, ""), (code, log));
        Assert.Contains($"The project needs Lispish 99.2 or later (below 100.0), and this is Lispish {Built}.", errors);
        Assert.Contains("project.lsp:2:13", errors);
    }

    [Fact]
    public void The_version_is_checked_before_anything_the_runtime_might_not_know()
    {
        Write("""
            (project todo
              (:from-the-future true)
              (:main 1 2 3)
              (:lispish "99.0"))
            """);
        var errors = Run().Errors;
        Assert.Contains("error: This Lispish is too old for the project", errors);
        Assert.DoesNotContain("from-the-future :", errors);
    }

    [Fact]
    public void The_project_file_is_data_and_is_not_evaluated()
    {
        Write($"""
            (project todo
              (:lispish "{Today}")
              (:main (say "evaluated")))
            """);
        var (code, log, _) = Run();
        Assert.Equal((1, ""), (code, log));
    }

    [Fact]
    public void A_project_can_be_read_without_running_it()
    {
        Write($"""
            ; comments are fine
            (project todo
              (:lispish "{Today}")
              (:packages ("A.B" "1.0.0") ("C" "2.*"))
              (:main "src/app.lsp"))
            """);
        var project = Lispish.Project.Read(Path.Combine(_folder.Path, "project.lsp"));
        Assert.Equal("todo", project.Name);
        Assert.Equal(Today, project.Requires.Written);
        Assert.Equal([("A.B", "1.0.0"), ("C", "2.*")], project.Packages.Select(r => (r.Id.Value, r.Version.Value)));
        // Where each was written, for what check and upgrade will say and change.
        Assert.Equal((4, 21), (project.Packages[0].Version.Position.Line, project.Packages[0].Version.Position.Column));
        Assert.Equal((3, 13), (project.RequiresWritten.Position.Line, project.RequiresWritten.Position.Column));
        Assert.Equal(Path.Combine(_folder.Path, "src", "app.lsp"), project.Main);
    }

    [Theory]
    [InlineData("99.0")]
    [InlineData("0.0.1")]
    public void A_project_for_another_version_can_be_read_though_not_opened(string version)
    {
        Write($"""
            (project todo
              (:from-another-version true)
              (:lispish "{version}")
              (:main "src/app.lsp"))
            """);
        var file = Path.Combine(_folder.Path, "project.lsp");
        var project = Lispish.Project.Read(file);
        Assert.Equal(("todo", version), (project.Name, project.Requires.Written));
        var refused = Assert.Throws<EvalException>(() => Lispish.Project.Open(file));
        Assert.Contains($"Lispish {version}", refused.Message);
    }

    [Theory]
    [InlineData("0.1.0", "0.1")]
    [InlineData("1.4.2", "1.4")]
    [InlineData("0.2.0-rc.1", "0.2.0-rc.1")]
    public void A_new_project_asks_for_what_is_running(string runtime, string asks)
    {
        Assert.Equal(asks, VersionRequirement.ForNewProject(runtime));
        Assert.True(VersionRequirement.Parse(asks)!.IsMetBy(runtime));
    }

    private EvalException Refused(string project)
    {
        Write(project);
        return Assert.Throws<EvalException>(
            () => Lispish.Project.Read(Path.Combine(_folder.Path, "project.lsp")));
    }

    [Fact]
    public void A_misspelt_main_file_is_offered_as_a_fix()
    {
        var error = Refused($"""(project a (:lispish "{Today}") (:main "src/ap.lsp"))""");
        var fix = Assert.Single(error.Diagnostic.Fixes);
        Assert.Equal(("\"src/app.lsp\"", Confidence.Likely), (Assert.Single(fix.Edits).Text, fix.Confidence));
    }

    [Theory]
    [InlineData("0.10")]
    [InlineData("1.20")]
    public void An_unquoted_version_is_quoted_as_it_is_written(string written)
    {
        var error = Refused($"""(project a (:lispish {written}) (:main "src/app.lsp"))""");
        Assert.Equal($"project: {written} is not a version of Lispish", error.Detail);
        Assert.Equal($"\"{written}\"", Assert.Single(Assert.Single(error.Diagnostic.Fixes).Edits).Text);
    }

    [Theory]
    [InlineData("(define x 1)")]
    [InlineData("(project (:lispish \"0.1\"))")]
    [InlineData("(project a \"b\")")]
    [InlineData("(project a (:lispish))")]
    public void The_shape_that_is_shown_asks_for_the_running_version(string project)
    {
        LispishVersion.Pretend("3.4.5");
        try
        {
            var hint = Refused(project.Replace("(:lispish \"0.1\")", "(:lispish \"3.4\")")).Diagnostic.Hint;
            Assert.Contains("(:lispish \"3.4\")", hint);
        }
        finally
        {
            LispishVersion.Pretend(null);
        }
    }

    // Where names differ only in case, as on macOS and Windows unless the disk is set up otherwise.
    [Fact]
    public void A_main_file_written_in_another_case_is_the_file_on_disk()
    {
        Write($"""(project a (:lispish "{Today}") (:main "SRC/App.lsp"))""");
        Assert.SkipUnless(File.Exists(Path.Combine(_folder.Path, "SRC", "App.lsp")), "names are told apart by case");

        var project = Path.Combine(_folder.Path, "project.lsp");
        var app = Path.Combine(_folder.Path, "src", "app.lsp");
        Assert.Equal(app, Lispish.Project.Read(project).Main);
        Assert.Equal(project, Lispish.Project.RunBy(app, out _));
        Assert.Equal(project, Lispish.Project.RunBy(Path.Combine(_folder.Path, "Src", "APP.lsp"), out _));
    }

    [Fact]
    public void A_folder_with_no_project_file_is_not_run()
    {
        var (code, _, errors) = Run();
        Assert.Equal(1, code);
        // The folder is given with the separator that Path.Combine leaves it.
        Assert.Contains("is a folder with no project.lsp.", errors);
    }
}
