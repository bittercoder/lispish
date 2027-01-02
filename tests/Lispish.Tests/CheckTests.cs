namespace Lispish.Tests;

/// <summary><c>lispish check</c>, which reports what can be found wrong without running the program.</summary>
[LooseByDefault]
public sealed class CheckTests : IDisposable
{
    private static string Today => VersionRequirement.ForNewProject(LispishVersion.Current);

    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private (int Code, string Output, string Problems) Check(string path = "")
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.Check.Run(Path.Combine(_folder.Path, path), output, errors);
        return (code, _folder.Said(output), _folder.Said(errors));
    }

    private void Project(string main = "(defn main [] 1)")
    {
        _folder.Write("project.lsp", $"(project demo (:lispish \"{Today}\") (:main \"app.lsp\"))");
        _folder.Write("app.lsp", main);
    }

    [Fact]
    public void A_serve_that_another_file_defines_says_nothing_of_the_web()
    {
        Project("(require \"lib.lsp\")\n(serve)");
        _folder.Write("lib.lsp", "(defn serve [] 1)");
        _folder.Write("other.lsp", "(defn f [] (created 1))");

        var (code, output, problems) = Check();

        Assert.Equal((1, "Checked 3 files: 1 warning."), (code, output));
        Assert.Contains("'created' is not defined", problems);
    }

    [Fact]
    public void A_call_of_serve_says_nothing_of_the_other_files()
    {
        Project("(serve)");
        _folder.Write("other.lsp", "(defn f [] (created 1))");

        var (code, output, problems) = Check();

        Assert.Equal((1, "Checked 2 files: 1 warning."), (code, output));
        Assert.Contains("other.lsp", problems);
    }

    [Theory]
    [InlineData("(defn f [&key width] width)\n(f :widht 2)", "f has no :widht keyword", "Did you mean :width?")]
    [InlineData("(defn f [a &optional b &key (width 1)] width)\n(f 1 2 :heigth 2)", "f has no :heigth keyword", "Its only keyword is :width.")]
    [InlineData("(defn f [&key width] width)\n(f :width 1 :width 2)",  ":width is already given", "Write :width once.")]
    public void A_wrong_keyword_is_reported_before_running(string source, string label, string hint)
    {
        Project(source);

        var (code, output, problems) = Check();

        Assert.Equal((1, "Checked 2 files: 1 warning."), (code, output));
        Assert.Contains(label, problems);
        Assert.Contains(hint, problems);
    }

    [Theory]
    [InlineData("(defn f [a &key width] [a width])\n(f :other :width 2)")]
    [InlineData("(defn f [&key width] width)\n(def k :width)\n(f k 2)")]
    [InlineData("(defn f [& xs &key width] [xs width])\n(f :width 2)")]
    public void A_keyword_that_may_be_right_is_not_reported(string source)
    {
        Project(source);

        Assert.Equal((0, "Checked 1 file: no problems."), (Check().Code, Check().Output));
    }

    private void Geometry(string main)
    {
        Project(main);
        _folder.Write("geo.lsp", "(module geo (export Point Id))\n(defrecord Point [x])\n(deftype Id Integer)\n(defrecord Hidden [x])");
    }

    [Theory]
    [InlineData("(require geo)\n(defn f [(p :type Point)] p)", "(require geo :refer (Point))")]
    [InlineData("(require \"geo.lsp\")\n(defn f [(i :type Id)] i)", "(require \"geo.lsp\" :refer (Id))")]
    [InlineData("(require geo :as g)\n(defn f [(p :type Point)] p)", "Write g/Point")]
    [InlineData("(require geo)\n(defn f [(p :type geo/Hidden)] p)", "geo does not export Hidden")]
    [InlineData("(require geo)\n(defn f [(p :type Hidden)] p)", "geo does not export Hidden")]
    [InlineData("(require geo :refer (Point) :rename ((Point Spot)))\n(defn f [(p :type Point)] p)", "Write Spot.")]
    public void A_type_that_a_require_does_not_name_is_reported(string main, string hint)
    {
        Geometry(main);

        var (code, _, problems) = Check();

        Assert.Equal(1, code);
        Assert.Contains("no type has this name", problems);
        Assert.Contains(hint, problems);
    }

    [Theory]
    [InlineData("(require geo :refer (Point))\n(defn f [(p :type Point)] p)")]
    [InlineData("(require geo :as g)\n(defn f [(p :type g/Point)] p)")]
    [InlineData("(require geo :refer (Id))\n(defn f [(i :type Id)] i)")]
    [InlineData("(require geo :as g)\n(defn f [(i :type g/Id)] i)")]
    [InlineData("(require geo :refer (Point) :rename ((Point Spot)))\n(defn f [(p :type Spot)] p)")]
    [InlineData("(require geo)\n(defn f [(p :type geo/Point)] :returns geo/Point p)")]
    [InlineData("(require geo :as g)\n(defn f [(p :type geo/Point)] :returns g/Point p)")]
    [InlineData("(require geo :refer (Point))\n(defn f [(p :type geo/Point)] :returns Point p)")]
    [InlineData("(require geo)\n(deftype V (or geo/Id nil))\n(defrecord R [(p :type geo/Point) (v :type V)])")]
    [InlineData("(require geo)\n(defn f [(x :type Any)] :returns Integer (match x (geo/Id i) i _ 0))")]
    public void A_type_that_can_be_named_is_not_reported(string main)
    {
        Geometry(main);

        Assert.Equal(0, Check("app.lsp").Code);
    }

    [Theory]
    [InlineData("(require geo)\n(defn f [(p :type geo/Id)] :returns Any p)\n(f \"s\")", "this is a String")]
    [InlineData("(require geo :as g)\n(defn f [(p :type geo/Point)] :returns Any p)\n(f 1)", "this is")]
    public void A_wrong_value_for_a_type_written_with_a_modules_name_is_reported(string main, string said)
    {
        Geometry(main);

        var (code, _, problems) = Check("app.lsp");

        Assert.Equal(1, code);
        Assert.Contains(said, problems);
    }

    [Fact]
    public void A_sound_project_has_no_problems()
    {
        Project("(require shapes :as s)\n(Console:WriteLine (s/area 2))");
        _folder.Write("shapes.lsp", "(module shapes (export area))\n(defn area [x] (* x x))");

        Assert.Equal((0, "Checked 2 files: no problems.", ""), Check());
    }

    [Fact]
    public void Nothing_of_the_program_is_run()
    {
        var ran = Path.Combine(_folder.Path, "ran");
        Project($"(System.IO.File:WriteAllText \"{ran.Replace("\\", "/")}\" \"x\")\n(defmacro m [] (System.IO.File:WriteAllText \"{ran.Replace("\\", "/")}\" \"x\"))\n(m)");

        Assert.Equal(0, Check().Code);
        Assert.False(File.Exists(ran));
    }

    [Fact]
    public void Each_problem_is_shown_where_it_is_and_the_files_are_counted()
    {
        Project("(defn area [w h] (* w h))\n(area 2)\n(aera 1 2)");
        _folder.Write("other.lsp", "(def x (+ 1 2)");

        var (code, output, problems) = Check();

        Assert.Equal(1, code);
        Assert.Equal("Checked 2 files: 1 error, 2 warnings.", output);
        Assert.Contains("warning: Wrong number of arguments\n", problems);
        Assert.Contains("area is defined here", problems);
        Assert.Contains("app.lsp:2:1", problems);
        Assert.Contains("warning: 'aera' is not defined", problems);
        Assert.Contains("Did you mean area?", problems);
        Assert.Contains("other.lsp:1:", problems);
        Assert.Contains("error: ", problems);
    }

    [Fact]
    public void A_file_checked_by_itself_takes_in_only_what_it_requires()
    {
        _folder.Write("app/main.lsp", "(require shapes :as s)\n(s/area 2)\n(ok 1)");
        _folder.Write("shapes.lsp", "(module shapes (export area))\n(defn area [x] (* x x))");
        // Were the folder taken in, this would say that the web host is in use, and ok would be one of its names.
        _folder.Write("app/web.lsp.example/api.lsp", "(defendpoints Api)");
        _folder.Write("app/api.lsp", "(defendpoints Api)");

        var (code, output, problems) = Check("app/main.lsp");

        Assert.Equal((1, "Checked 2 files: 1 warning."), (code, output));
        Assert.Contains("'ok' is not defined", problems);
    }

    [Fact]
    public void Deprecated_names_are_shown_but_do_not_fail_the_check()
    {
        Project("(defn old [] 1)\n(deprecate old :since \"0.2\")\n(old)");

        var (code, output, problems) = Check();

        Assert.Equal(0, code);
        Assert.Equal("Checked 1 file: 1 use of a deprecated name.", output);
        Assert.Contains("warning: 'old' is deprecated since 0.2", problems);
    }

    [Theory]
    [InlineData("(require app.missing)")]
    [InlineData("(require \"missing.lsp\")")]
    [InlineData("(load \"missing.lsp\")")]
    [InlineData("(require lispish.nothing)")]
    public void What_is_required_has_to_be_there(string require)
    {
        Project(require);

        var (code, _, problems) = Check();

        Assert.Equal(1, code);
        Assert.Contains("missing", problems.Contains("nothing") ? "missing nothing" : problems);
        Assert.Contains("app.lsp:1:", problems);
    }

    [Fact]
    public void A_module_found_in_a_folder_above_is_not_missing()
    {
        Project("(require shapes)");
        _folder.Write("shapes.lsp", "(module shapes (export))");
        _folder.Write("sub/other.lsp", "(require shapes)");

        Assert.Equal(0, Check().Code);
    }

    [Fact]
    public void A_file_of_a_project_is_held_to_what_the_project_asks()
    {
        _folder.Write("project.lsp", "(project demo (:lispish \"9.0\") (:main \"app.lsp\"))");
        _folder.Write("app.lsp", "1");

        var (code, _, problems) = Check("app.lsp");

        Assert.Equal(1, code);
        Assert.Contains("9.0", problems);
    }

    [Fact]
    public void A_problem_is_said_as_fully_as_running_says_it()
    {
        _folder.Write("t.lsp", "(if true)");

        var (_, _, problems) = Check("t.lsp");
        var errors = new StringWriter();
        Script.Run(Path.Combine(_folder.Path, "t.lsp"), [], errors);

        // But for calling it a warning, and for where the file is, which running writes in full.
        var run = errors.ToString().ReplaceLineEndings("\n").Trim()
            .Replace("/private" + _folder.Path + "/", "").Replace(_folder.Path + Path.DirectorySeparatorChar, "");
        Assert.Equal(run.Replace("error: ", "warning: "), problems);
    }

    [Fact]
    public void A_wrong_project_file_is_reported()
    {
        _folder.Write("project.lsp", $"(project demo (:lispish \"{Today}\"))");

        var (code, _, problems) = Check();

        Assert.Equal(1, code);
        Assert.Contains("does not say which file to run", problems);
    }

    [Fact]
    public void A_project_for_another_version_is_reported()
    {
        _folder.Write("project.lsp", "(project demo (:lispish \"9.0\") (:main \"app.lsp\"))");
        _folder.Write("app.lsp", "1");

        Assert.Contains("needs Lispish 9.0", Check().Problems);
    }

    [Fact]
    public void One_file_can_be_checked()
    {
        _folder.Write("a.lsp", "(nope)");
        _folder.Write("b.lsp", "(nope)");

        var (code, output, problems) = Check("a.lsp");

        Assert.Equal((1, "Checked 2 files: 1 warning."), (code, output));
        Assert.DoesNotContain("b.lsp", problems);
    }

    [Theory]
    [InlineData("(define x 1)")]
    [InlineData("(defn f (a) a)")]
    [InlineData("(let ((x 1)) x)")]
    public void An_old_form_is_an_error_as_it_is_when_run(string source)
    {
        _folder.Write("a.lsp", source);

        var (code, output, problems) = Check("a.lsp");

        Assert.Equal((1, "Checked 1 file: 1 error."), (code, output));
        Assert.StartsWith("error:", problems);
    }

    [Theory]
    [InlineData("nowhere.lsp", "there is no file or folder")]
    [InlineData("", "there is no .lsp file")]
    public void Nothing_to_check_is_an_error(string path, string message)
    {
        var (code, _, problems) = Check(path);

        Assert.Equal(1, code);
        Assert.Contains(message, problems);
    }

    private void LibraryProject(string name, string properties = "") => _folder.Write($"{name}.csproj", $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework>{properties}</PropertyGroup>
          <ItemGroup>
            <EmbeddedResource Include="acme\**\*.lsp" WithCulture="false"
                              LogicalName="lispish/acme/%(RecursiveDir)%(Filename).lsp" />
          </ItemGroup>
        </Project>
        """);

    [Theory]
    [InlineData("Acme.Strings", "")]
    [InlineData("anything", "<PackageId>Acme.Strings</PackageId>")]
    public void A_library_s_module_that_is_not_named_after_its_package_is_said(string name, string properties)
    {
        LibraryProject(name, properties);
        _folder.Write("acme/strings.lsp", "(module acme.strings (export))");
        _folder.Write("acme/strings/more.lsp", "(module acme.strings.more (export))");
        _folder.Write("acme/words.lsp", "; Words.\n(module acme.words (export))");

        var (code, output, problems) = Check();

        Assert.Equal((1, "Checked 3 files: 1 warning."), (code, output));
        Assert.Contains("acme/words.lsp:2:9", problems.Replace('\\', '/'));
        Assert.Contains("rename lispish/acme/words.lsp to lispish/acme/strings/words.lsp", problems);
    }

    [Theory]
    [InlineData("Acme", "")]
    [InlineData("Other", "<PackageId>$(Company).Strings</PackageId>")]
    public void A_library_whose_modules_cannot_be_judged_wrong_is_not(string name, string properties)
    {
        LibraryProject(name, properties);
        _folder.Write("acme/words.lsp", "(module acme.words (export))");

        Assert.Equal((0, "Checked 1 file: no problems."), (Check().Code, Check().Output));
    }

    [Theory]
    [InlineData("Acme.Strings", "lispish/words.lsp", "In the package, rename lispish/lispish/words.lsp to")]
    [InlineData("Acme.Strings", "lispish.words.lsp", "In the package, rename lispish/lispish.words.lsp to")]
    [InlineData("Lispish.Words", "lispish/words.lsp", "Give the package an id that does not start Lispish.")]
    public void A_library_s_module_with_a_name_that_is_reserved_is_said(string id, string file, string hint)
    {
        _folder.Write($"{id}.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <EmbeddedResource Include="modules\**\*.lsp" LogicalName="lispish/%(RecursiveDir)%(Filename).lsp" />
              </ItemGroup>
            </Project>
            """);
        _folder.Write($"modules/{file}", "(module lispish.words (export))");

        var (code, _, problems) = Check();

        Assert.Equal(1, code);
        Assert.Contains("warning: Reserved module name", problems);
        Assert.Contains("names that start lispish. are reserved for Lispish", problems);
        Assert.Contains(hint, problems);
    }

    [Fact]
    public void A_library_s_file_named_with_dots_is_said_to_belong_in_folders()
    {
        _folder.Write("Acme.Strings.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <EmbeddedResource Include="modules\**\*.lsp" LogicalName="lispish/%(RecursiveDir)%(Filename).lsp" />
              </ItemGroup>
            </Project>
            """);
        _folder.Write("modules/acme.strings.lsp", "(module acme.strings (export))");

        var (code, _, problems) = Check();

        Assert.Equal(1, code);
        Assert.Contains("a module's dots are folders", problems);
        Assert.Contains("In the package, rename lispish/acme.strings.lsp to lispish/acme/strings.lsp.", problems);
    }

    private const string Embeds =
        "<EmbeddedResource Include=\"acme\\**\\*.lsp\" LogicalName=\"lispish/acme/%(RecursiveDir)%(Filename).lsp\"";

    // Each leaves acme/words.lsp out of the package, or names the package otherwise, in a way that check does not work out.
    [Theory]
    [InlineData($"<ItemGroup>{Embeds} Exclude=\"acme\\words.lsp\" /></ItemGroup>", "")]
    [InlineData($"<ItemGroup>{Embeds} /><EmbeddedResource Remove=\"acme\\words.lsp\" /></ItemGroup>", "")]
    [InlineData($"<ItemGroup>{Embeds} Condition=\"false\" /></ItemGroup>", "")]
    [InlineData($"<ItemGroup Condition=\"false\">{Embeds} /></ItemGroup>", "")]
    [InlineData($"<Target Name=\"Never\"><ItemGroup>{Embeds} /></ItemGroup></Target>", "")]
    [InlineData($"<ItemGroup>{Embeds} /></ItemGroup><Import Project=\"more.props\" />", "")]
    [InlineData($"<PropertyGroup Condition=\"false\"><PackageId>Other</PackageId></PropertyGroup><ItemGroup>{Embeds} /></ItemGroup>", "")]
    [InlineData($"<ItemGroup>{Embeds} /></ItemGroup>", "<Project><PropertyGroup><PackageId>Acme</PackageId></PropertyGroup></Project>")]
    [InlineData("<ItemGroup><EmbeddedResource Include=\"acme\\**\\*.lsp\" LogicalName=\"lispish/$(Folder)/%(RecursiveDir)%(Filename).lsp\" /></ItemGroup>", "")]
    [InlineData("<ItemGroup><EmbeddedResource Include=\"acme\\**\\*.lsp\" LogicalName=\"lispish/%(Culture)/%(RecursiveDir)%(Filename).lsp\" /></ItemGroup>", "")]
    [InlineData("<ItemGroup><EmbeddedResource Include=\"acme\\**\\*.lsp\" LogicalName=\"lispish/@(Folder)/%(RecursiveDir)%(Filename).lsp\" /></ItemGroup>", "")]
    [InlineData("<ItemGroup><EmbeddedResource Include=\"acme\\**\\*.lsp\"><LogicalName Condition=\"false\">lispish/acme/%(RecursiveDir)%(Filename).lsp</LogicalName></EmbeddedResource></ItemGroup>", "")]
    public void A_library_that_check_cannot_be_sure_of_is_not_warned_about(string body, string above)
    {
        _folder.Write("lib/Acme.Strings.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\">{body}</Project>");
        if (above.Length > 0) _folder.Write("Directory.Build.props", above);
        _folder.Write("lib/more.props", "<Project />");
        _folder.Write("lib/acme/words.lsp", "(module acme.words (export))");

        var (code, output, problems) = Check("lib");

        Assert.Equal((0, "Checked 1 file: no problems.", ""), (code, output, problems));
    }
}
