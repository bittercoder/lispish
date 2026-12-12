using Lispish;

namespace Lispish.Tests;

public sealed class LoadTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private (int Code, string Log, string Errors) Run(string source)
    {
        _folder.Write("main.lsp", "(define (say x) (.Append log x))\n" + source);
        return _folder.Run("main.lsp");
    }

    [Theory]
    [InlineData("load")]
    [InlineData("require")]
    public void Makes_what_another_file_defines_available(string how)
    {
        _folder.Write("greet.lsp", "(define (greet) \"hi\")");
        Assert.Equal((0, "hi", ""), Run($"({how} \"greet.lsp\") (say (greet))"));
    }

    [Fact]
    public void Paths_are_relative_to_the_file_they_are_written_in()
    {
        _folder.Write("lib/a.lsp", "(require \"b.lsp\")\n(define (load-c) (load \"c.lsp\"))");
        _folder.Write("lib/b.lsp", "(say \"b\")");
        _folder.Write("lib/c.lsp", "(say \"c\")");
        Assert.Equal((0, "bc", ""), Run("(require \"lib/a.lsp\") (load-c)"));
    }

    [Fact]
    public void Load_evaluates_every_time_and_require_once()
    {
        _folder.Write("a.lsp", "(say \"a\")");
        _folder.Write("lib/b.lsp", "(say \"b\")");
        Assert.Equal((0, "aab", ""),
            Run("(load \"a.lsp\") (load \"a.lsp\") (require \"lib/b.lsp\") (require \"lib/../lib/b.lsp\")"));
    }

    [Fact]
    public void Load_gives_the_last_value()
    {
        _folder.Write("a.lsp", "1 2");
        Assert.Equal((0, "2", ""), Run("(say (load \"a.lsp\"))"));
    }

    [Fact]
    public void An_error_in_another_file_names_it_even_when_called_later()
    {
        _folder.Write("bad.lsp", "(define (fail)\n  (/ 1 0))");
        var (code, _, errors) = Run("(require \"bad.lsp\")\n(fail)");
        Assert.Equal(1, code);
        Assert.Contains("bad.lsp, line 2, column 3", errors);
    }

    [Fact]
    public void Files_that_require_each_other_are_an_error()
    {
        _folder.Write("a.lsp", "(require \"b.lsp\")");
        _folder.Write("b.lsp", "(require \"a.lsp\")");
        var (code, _, errors) = Run("(require \"a.lsp\")");
        Assert.Equal(1, code);
        Assert.Contains("require: circular reference", errors);
    }

    [Fact]
    public void A_file_that_failed_is_evaluated_again_when_required_again()
    {
        _folder.Write("a.lsp", "(say \"a\") (/ 1 0)");
        Assert.Equal("aa", Run("(try (require \"a.lsp\") (catch System.Exception e 1)) (require \"a.lsp\")").Log);
    }

    [Fact]
    public void A_path_passed_on_by_the_language_is_relative_to_the_file_being_evaluated()
    {
        _folder.Write("lib/a.lsp", "(some load (list \"b.lsp\"))");
        _folder.Write("lib/b.lsp", "(say \"b\")");
        Assert.Equal((0, "b", ""), Run("(require \"lib/a.lsp\")"));
    }

    [Fact]
    public void A_path_written_in_a_template_is_relative_to_the_macros_file()
    {
        _folder.Write("lib/m.lsp", "(defmacro helper () `(require \"h.lsp\"))\n(defmacro again () `(load \"h.lsp\"))");
        _folder.Write("lib/h.lsp", "(say \"h\")");
        Assert.Equal((0, "hh", ""), Run("(require \"lib/m.lsp\") (helper) (again)"));
    }

    [Fact]
    public void A_file_being_required_can_wait_for_a_thread_that_requires_another()
    {
        _folder.Write("a.lsp", """
            (say (.Wait (System.Threading.Tasks.Task:Run (cast System.Action (lambda () (require "util.lsp"))))
                        (cast System.Int32 5000)))
            """);
        _folder.Write("util.lsp", "1");
        Assert.Equal((0, "True", ""), Run("(require \"a.lsp\")"));
    }

    [Fact]
    public void A_form_that_looks_like_a_load_is_left_alone_where_load_is_not_the_builtin()
    {
        _folder.Write("lib/d.lsp", "(define (data load) `(load \"x.lsp\"))");
        Assert.Equal((0, "(load \"x.lsp\")", ""), Run("(require \"lib/d.lsp\") (say (pr-str (data 1)))"));
    }

    [Fact]
    public void A_failure_inside_a_loaded_file_is_not_blamed_on_the_load()
    {
        _folder.Write("lib/a.lsp", "(System.IO.File:ReadAllText \"no-such-data.txt\")");
        var (code, _, errors) = Run("(require \"lib/a.lsp\")");
        Assert.Equal(1, code);
        Assert.Contains("no-such-data.txt", errors);
        Assert.DoesNotContain("require: Could not find", errors);
    }

    [Theory]
    [InlineData("load: file not found", "(load \"none.lsp\")")]
    [InlineData("load expects (load \"path\")", "(load 1)")]
    [InlineData("require expects (require \"path\" [:as alias]", "(require)")]
    public void Errors(string message, string source) => Assert.Contains(message, Run(source).Errors);
}
