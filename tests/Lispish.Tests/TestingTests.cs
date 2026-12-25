namespace Lispish.Tests;

/// <summary><c>lispish test</c> and the module <c>lispish.testing</c>.</summary>
public sealed class TestingTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private (int Code, string Output, string Errors) Test(string path = "")
    {
        var (output, errors) = (new StringWriter(), new StringWriter());
        var code = Testing.Run(Path.Combine(_folder.Path, path), output, errors);
        string Said(StringWriter writer) => writer.ToString().ReplaceLineEndings("\n")
            .Replace("/private" + _folder.Path + "/", "").Replace(_folder.Path + Path.DirectorySeparatorChar, "").Trim();
        return (code, Said(output), Said(errors));
    }

    private const string Require = "(require lispish.testing :refer (deftest is throws?))\n";

    private void Project()
    {
        _folder.Write("project.lsp", "(project demo (:lispish \"0.1\") (:main \"app.lsp\"))");
        _folder.Write("app.lsp", "(Console:WriteLine \"the program ran\")\n(exit 3)");
        _folder.Write("shapes.lsp", "(module shapes (export area))\n(define (area x) (* x x))");
    }

    [Fact]
    public void Runs_the_tests_of_each_file_in_tests()
    {
        Project();
        _folder.Write("tests/area.lsp", Require + "(require shapes :as s)\n(deftest \"squares\" (is (= 4 (s/area 2))))");
        _folder.Write("tests/deep/more.lsp", Require + "(deftest \"true\" (is true))\n(deftest \"throws\" (is (throws? (/ 1 0))))");

        Assert.Equal((0, "3 tests passed.", ""), Test());
    }

    [Fact]
    public void A_failure_names_the_test_and_shows_both_values()
    {
        Project();
        _folder.Write("tests/area.lsp", Require + "(deftest \"fine\" (is (= 1 1)))\n(deftest \"adds\" (is (= 4 (+ 2 3))))\n"
            + "(deftest \"after\" (is (< 1 2)))");

        var (code, output, errors) = Test();

        Assert.Equal((1, "3 tests: 2 passed, 1 failed."), (code, output));
        Assert.Contains("failed: tests/area.lsp: adds", errors);
        Assert.Contains("area.lsp:3:", errors);
        Assert.Contains("these are not equal", errors);
        Assert.Contains("Expected:\n\n    4", errors);
        Assert.Contains("    5", errors);
    }

    [Fact]
    public void A_test_that_throws_fails_and_the_rest_run()
    {
        _folder.Write("t.lsp", Require + "(deftest \"boom\" (/ 1 0))\n(deftest \"ok\" (is true))");

        var (code, output, errors) = Test("t.lsp");

        Assert.Equal((1, "2 tests: 1 passed, 1 failed."), (code, output));
        Assert.Contains("failed: t.lsp: boom", errors);
    }

    [Fact]
    public void A_test_may_await()
    {
        _folder.Write("t.lsp", Require + "(define-async (one) 1)\n(deftest \"waits\" (is (= 2 (await (one)))))");

        var (code, _, errors) = Test("t.lsp");

        Assert.Equal(1, code);
        Assert.Contains("these are not equal", errors);
    }

    [Fact]
    public void Each_file_is_run_on_its_own()
    {
        Project();
        _folder.Write("tests/a.lsp", Require + "(define x 1)\n(deftest \"same name\" (is (= x 1)))");
        _folder.Write("tests/b.lsp", Require + "(deftest \"same name\" (is (throws? x)))");

        Assert.Equal((0, "2 tests passed.", ""), Test());
    }

    [Fact]
    public void A_file_that_cannot_be_loaded_is_a_failure()
    {
        Project();
        _folder.Write("tests/a.lsp", "(nope)");
        _folder.Write("tests/b.lsp", Require + "(deftest \"ok\" (is true))");

        var (code, output, errors) = Test();

        Assert.Equal((1, "1 test: 1 passed. 1 file could not be loaded."), (code, output));
        Assert.Contains("failed: tests/a.lsp", errors);
    }

    [Fact]
    public void A_file_of_a_project_has_the_projects_version_checked()
    {
        _folder.Write("project.lsp", "(project demo (:lispish \"9.0\") (:main \"app.lsp\"))");
        _folder.Write("app.lsp", "1");
        _folder.Write("tests/a.lsp", Require + "(deftest \"ok\" (is true))");

        Assert.Contains("needs Lispish 9.0", Test("tests/a.lsp").Errors);
    }

    [Theory]
    [InlineData("", "there are no tests")]
    [InlineData("nowhere.lsp", "there is no file nowhere.lsp")]
    public void Nothing_to_run_is_an_error(string path, string message)
    {
        Project();

        var (code, _, errors) = Test(path);

        Assert.Equal(1, code);
        Assert.Contains(message, errors.Replace("there is no file or folder", "there is no file"));
    }

    [Fact]
    public void A_folder_without_a_project_needs_a_file()
    {
        _folder.Write("a.lsp", "1");
        Assert.Contains("there is no project.lsp", Test().Errors);
    }
}
