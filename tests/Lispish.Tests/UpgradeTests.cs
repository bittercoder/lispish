using System.Text;

namespace Lispish.Tests;

/// <summary><c>lispish upgrade</c>, which moves a project to the Lispish that is running, or one it can stand in for.</summary>
public sealed class UpgradeTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose()
    {
        LispishVersion.Pretend(null);
        _folder.Dispose();
    }

    public UpgradeTests() => LispishVersion.Pretend("0.3.1");

    private const string Written = """
        ; The shop.
        (project shop
          (:lispish "0.2")   ; moved by lispish upgrade
          (:main "app.lsp"))

        """;

    private (int Code, string Output, string Errors) Upgrade(string? to = null, string path = "")
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Lispish.Upgrade.Run(Path.Combine(_folder.Path, path), to, output, errors);
        return (code, _folder.Said(output), _folder.Said(errors));
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(_folder.Path, name));

    private void Project(string text = Written)
    {
        _folder.Write("project.lsp", text);
        _folder.Write("app.lsp", "(Console:WriteLine \"ran\")");
    }

    [Fact]
    public void Changes_only_the_version()
    {
        Project();

        var (code, output, errors) = Upgrade();

        Assert.Equal((0, ""), (code, errors));
        Assert.Equal(Written.Replace("\"0.2\"", "\"0.3\""), Read("project.lsp"));
        Assert.Equal("project.lsp: (:lispish \"0.2\") is now (:lispish \"0.3\").\nNext: lispish check, then lispish test.", output);
    }

    [Theory]
    [InlineData("0.5", "0.6.0")]
    [InlineData("0.2", "0.6.0")]
    [InlineData("0.5.2", "0.6.0-rc.1")]
    public void Says_that_the_syntax_changed_on_the_way_to_0_6(string from, string running)
    {
        LispishVersion.Pretend(running);
        Project(Written.Replace("0.2", from));

        var output = Upgrade().Output;

        Assert.Contains("The syntax changed in Lispish 0.6", output);
        Assert.EndsWith("upgrading.html#from-05\nNext: lispish check, then lispish test.", output);
    }

    [Theory]
    [InlineData("0.2", "0.3.1")]
    [InlineData("0.6", "0.6.1")]
    [InlineData("0.6", "0.7.0")]
    public void Says_nothing_of_the_syntax_otherwise(string from, string running)
    {
        LispishVersion.Pretend(running);
        Project(Written.Replace("0.2", from));

        Assert.DoesNotContain("syntax", Upgrade().Output);
    }

    [Theory]
    [InlineData("0.7", "0.8.0")]
    [InlineData("0.6", "0.8.0-rc.1")]
    [InlineData("0.7.2", "0.9.0")]
    public void Says_what_broke_on_the_way_to_0_8(string from, string running)
    {
        LispishVersion.Pretend(running);
        Project(Written.Replace("0.2", from));

        var output = Upgrade().Output;

        Assert.Contains("Lispish 0.8 can stop a program that ran before", output);
        Assert.DoesNotContain("from-05", output);
        Assert.Contains("upgrading.html#from-07\n", output);
    }

    [Fact]
    public void An_upgrade_across_0_6_and_0_8_says_both_in_order()
    {
        LispishVersion.Pretend("0.8.0");
        Project(Written.Replace("0.2", "0.5"));

        var output = Upgrade().Output;

        Assert.Contains("upgrading.html#from-05\nLispish 0.8 can stop", output);
        Assert.Contains("upgrading.html#from-07\n", output);
    }

    [Theory]
    [InlineData("0.6", "0.7.0")]
    [InlineData("0.8", "0.8.1")]
    [InlineData("0.8", "0.9.0")]
    public void Says_nothing_of_0_8_otherwise(string from, string running)
    {
        LispishVersion.Pretend(running);
        Project(Written.Replace("0.2", from));

        Assert.DoesNotContain("from-07", Upgrade().Output);
    }

    [Fact]
    public void Says_when_lispish_test_will_find_no_tests()
    {
        Project();
        _folder.Write("tests/app.lsp", "(require \"../app.lsp\")\n(unless (= 1 1) (throw \"no\"))");

        var (code, output, _) = Upgrade();

        Assert.Equal(0, code);
        Assert.EndsWith(
            "lispish test runs only what is in a deftest, and no file in tests/ has one. Require the tests module with "
            + "(require lispish.testing :refer (deftest is)) and put each check in a test, as in "
            + "(deftest \"adds\" (is (= 3 (+ 1 2)))).\nNext: lispish check, then lispish test.", output);
    }

    // The word alone is not a test.
    [Theory]
    [InlineData("; TODO: make these (deftest ...)\n(def x 1)")]
    [InlineData("(def s \"(deftest\")")]
    [InlineData("(def form '(deftest \"a\" 1))")]
    public void A_mention_of_deftest_is_not_a_test(string script)
    {
        Project();
        _folder.Write("tests/app.lsp", script);

        Assert.Contains("no file in tests/ has one", Upgrade().Output);
    }

    [Theory]
    [InlineData("(require lispish.testing :as t)\n(t/deftest \"a\" (t/is true))")]
    [InlineData("(require lispish.testing :refer (deftest is))\n(when true (deftest \"a\" (is true)))")]
    public void A_deftest_however_it_is_reached_is_a_test(string script)
    {
        Project();
        _folder.Write("tests/app.lsp", script);

        Assert.DoesNotContain("no file in tests/", Upgrade().Output);
    }

    [Fact]
    public void Says_nothing_of_tests_that_use_deftest()
    {
        Project();
        _folder.Write("tests/app.lsp", "(require lispish.testing :refer (deftest is))\n(deftest \"a\" (is true))");

        Assert.DoesNotContain("deftest", Upgrade().Output);
    }

    [Fact]
    public void Keeps_line_endings_and_a_byte_order_mark()
    {
        var path = _folder.Write("project.lsp", "");
        _folder.Write("app.lsp", "1");
        File.WriteAllText(path, Written.ReplaceLineEndings("\r\n"), new UTF8Encoding(true));

        Upgrade();

        var expected = Encoding.UTF8.GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(Written.ReplaceLineEndings("\r\n").Replace("\"0.2\"", "\"0.3\"")));
        Assert.Equal(expected, File.ReadAllBytes(path));
    }

    [Fact]
    public void A_version_can_be_given()
    {
        Project();

        Assert.Equal(0, Upgrade("0.3.1").Code);
        Assert.Contains("(:lispish \"0.3.1\")", Read("project.lsp"));
    }

    [Theory]
    [InlineData("0.4", "cannot run a project for Lispish 0.4")]
    [InlineData("0.3.2", "cannot run a project for Lispish 0.3.2")]
    [InlineData("next", "next is not a version")]
    public void A_version_that_this_Lispish_cannot_run_is_refused(string to, string message)
    {
        Project();

        var (code, _, errors) = Upgrade(to);

        Assert.Equal(1, code);
        Assert.Contains(message, errors);
        Assert.Equal(Written, Read("project.lsp"));
    }

    [Fact]
    public void A_project_that_already_asks_for_it_is_left_alone()
    {
        Project(Written.Replace("0.2", "0.3"));

        var (code, output, _) = Upgrade();

        Assert.Equal(0, code);
        Assert.StartsWith("project.lsp already asks for Lispish 0.3.", output);
    }

    [Fact]
    public void Says_which_images_in_other_files_to_change()
    {
        Project();
        _folder.Write("Dockerfile", "FROM ghcr.io/bittercoder/lispish:0.2 AS build\nRUN true\n\nFROM ghcr.io/bittercoder/lispish-web:0.2\n");
        _folder.Write(".github/workflows/ci.yml", "    image: ghcr.io/bittercoder/lispish:0.2.1\n");
        _folder.Write("compose.yaml", "image: ghcr.io/bittercoder/lispish:0.3\nimage: ghcr.io/bittercoder/lispish:${TAG}\n");

        var output = Upgrade().Output;

        Assert.Contains("Change these too:\n", output);
        Assert.Contains("  .github/workflows/ci.yml:1: ghcr.io/bittercoder/lispish:0.2.1 to ghcr.io/bittercoder/lispish:0.3\n", output);
        Assert.Contains("  Dockerfile:1: ghcr.io/bittercoder/lispish:0.2 to ghcr.io/bittercoder/lispish:0.3\n", output);
        Assert.Contains("  Dockerfile:4: ghcr.io/bittercoder/lispish-web:0.2 to ghcr.io/bittercoder/lispish-web:0.3\n", output);
        Assert.DoesNotContain("compose.yaml", output);
    }

    [Fact]
    public void An_image_for_another_framework_keeps_it()
    {
        Project();
        _folder.Write("Dockerfile", "FROM ghcr.io/bittercoder/lispish:0.2-net10.0\nFROM ghcr.io/bittercoder/lispish-web:0.3-net10.0\n");

        var output = Upgrade().Output;

        Assert.Contains(
            "  Dockerfile:1: ghcr.io/bittercoder/lispish:0.2-net10.0 to ghcr.io/bittercoder/lispish:0.3-net10.0\n", output);
        Assert.DoesNotContain("Dockerfile:2", output);
    }

    [Fact]
    public void A_project_that_cannot_be_read_is_not_changed()
    {
        Project("(project shop (:lispish \"0.2\") (:mian \"app.lsp\"))");

        var (code, _, errors) = Upgrade();

        Assert.Equal(1, code);
        Assert.Contains("no :mian clause", errors);
        Assert.Contains("\"0.2\"", Read("project.lsp"));
    }

    [Fact]
    public void There_has_to_be_a_project()
    {
        var (code, _, errors) = Upgrade();
        Assert.Equal(1, code);
        Assert.Contains("there is no project.lsp", errors);
    }

    [Fact]
    public void An_upgraded_application_passes_a_check_and_its_tests()
    {
        // Untyped code, which only passes because the upgrade keeps it loose.
        LispishVersion.Pretend("0.9.0");
        Project();
        _folder.Write("shapes.lsp", "(module shapes (export area))\n(defn area [x] (* x x))");
        _folder.Write("tests/area.lsp",
            "(require lispish.testing :refer (deftest is))\n(require shapes :as s)\n(deftest \"squares\" (is (= 4 (s/area 2))))");

        var (output, errors) = (new StringWriter(), new StringWriter());
        Assert.Equal(1, Lispish.Check.Run(_folder.Path, output, errors));
        Assert.Contains("is for an earlier Lispish", errors.ToString());

        Assert.Equal(0, Upgrade().Code);
        Assert.Equal(0, Lispish.Check.Run(_folder.Path, output, errors));
        Assert.Equal(0, Testing.Run(_folder.Path, output, errors));
    }

    [Fact]
    public void A_version_that_is_not_one_is_refused_and_not_written_over()
    {
        const string wrong = "(project demo (:lispish \"newest\") (:main \"app.lsp\"))";
        Project(wrong);

        var (code, _, errors) = Upgrade();

        Assert.Equal(1, code);
        Assert.Contains("is not a version", errors);
        Assert.Equal(wrong, Read("project.lsp"));
    }

    [Fact]
    public void The_old_strict_clause_is_written_as_language_settings()
    {
        Project($"(project p\n  (:lispish \"{LispishVersion.Current}\")\n  (:main \"app.lsp\")\n  (:strict)) ; kept");
        var (code, output, _) = Upgrade(LispishVersion.Current);
        Assert.Equal(0, code);
        Assert.Contains("(:strict) is now (:language :types :strict)", output);
        Assert.EndsWith("(:language :types :strict)) ; kept", Read("project.lsp"));
    }

    [Fact]
    public void Keeps_a_project_from_before_strict_was_the_default_as_loose_as_it_was()
    {
        LispishVersion.Pretend("0.9.0");
        Project("(project p\n  (:lispish \"0.8\")\n  (:main \"app.lsp\")) ; kept");

        var (code, output, _) = Upgrade();

        Assert.Equal(0, code);
        Assert.Equal("(project p\n  (:lispish \"0.9\")\n  (:main \"app.lsp\")\n  (:language :types :loose)) ; kept",
            Read("project.lsp"));
        Assert.Contains("project.lsp: added (:language :types :loose)", output);
        Assert.Contains("upgrading.html#from-08", output);
    }

    [Theory]
    [InlineData("0.8", "0.9.0", "(:language :types :strict)")]
    [InlineData("0.9", "0.9.1", "")]
    [InlineData("0.7", "0.8.0", "")]
    public void Adds_no_language_setting_where_none_is_needed(string from, string running, string clause)
    {
        LispishVersion.Pretend(running);
        Project($"(project p (:lispish \"{from}\") (:main \"app.lsp\") {clause})");

        var (code, output, _) = Upgrade();

        Assert.Equal(0, code);
        Assert.DoesNotContain(":loose", Read("project.lsp") + output.Split("Lispish 0.9")[0]);
    }

    [Fact]
    public void A_comment_after_the_last_clause_stays_with_it()
    {
        LispishVersion.Pretend("0.9.0");
        Project("(project p\n  (:lispish \"0.8\")\n  (:main \"app.lsp\") ; the start\n  )\n");

        Assert.Equal(0, Upgrade().Code);

        Assert.Equal(
            "(project p\n  (:lispish \"0.9\")\n  (:main \"app.lsp\") ; the start\n  (:language :types :loose)\n  )\n",
            Read("project.lsp"));
    }

    [Fact]
    public void The_added_setting_ends_its_line_as_the_file_does()
    {
        LispishVersion.Pretend("0.9.0");
        Project("(project p\r\n  (:lispish \"0.8\")\r\n  (:main \"app.lsp\") ; main\r\n  )\r\n");

        Assert.Equal(0, Upgrade().Code);

        Assert.Equal(
            "(project p\r\n  (:lispish \"0.9\")\r\n  (:main \"app.lsp\") ; main\r\n  (:language :types :loose)\r\n  )\r\n",
            Read("project.lsp"));
    }
}
