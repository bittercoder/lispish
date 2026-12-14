using Lispish;

namespace Lispish.Tests;

// Runs alone: what it reads back is shared by the whole process.
[TestClass(DisableParallelization = true)]
public sealed class ModuleTests : IDisposable
{
    private readonly ScriptFolder _folder = new();
    public void Dispose() => _folder.Dispose();

    private (int Code, string Log, string Errors) Run(string source)
    {
        _folder.Write("main.lsp", "(define (say x) (.Append log x))\n" + source);
        return _folder.Run("main.lsp");
    }

    private void Module(string file, string name, string exports, string body = "") =>
        _folder.Write(file, $"(module {name} (export {exports}))\n{body}");

    [Fact]
    public void An_exported_name_is_reached_through_the_alias()
    {
        Module("s.lsp", "acme.strings", "shout", "(define (shout x) (.ToString (.Append (new System.Text.StringBuilder x) \"!\")))");
        Assert.Equal((0, "hi!", ""), Run("(require \"s.lsp\" :as s) (say (s/shout \"hi\"))"));
    }

    [Fact]
    public void A_name_that_is_not_exported_is_private()
    {
        Module("s.lsp", "acme.strings", "shout", "(define (hidden) 1) (define (shout x) (hidden))");
        var (code, _, errors) = Run("(require \"s.lsp\" :as s) (s/hidden)");
        Assert.Equal(1, code);
        Assert.Contains("acme.strings does not export hidden", errors);
    }

    [Fact]
    public void What_a_module_defines_does_not_reach_the_global_scope()
    {
        Module("s.lsp", "m", "a", "(define a 1) (define b 2)");
        var (code, _, errors) = Run("(require \"s.lsp\" :as s) (say b)");
        Assert.Equal(1, code);
        Assert.Contains("b", errors);
    }

    private const string Shapes = "(defunion shape (circle radius) (square side))";

    [Fact]
    public void Two_modules_with_a_union_of_the_same_name_both_check_for_missing_cases()
    {
        Module("a.lsp", "a", "area", Shapes + " (define (area s) (match s (circle r) r))");
        Module("b.lsp", "b", "size", "(defunion shape (blob) (dot)) (define (size s) (match s (blob) 1))");
        var (code, log, errors) = Run("""
            (require "a.lsp" :as a)
            (require "b.lsp" :as b)
            (try (a/area 1) (catch System.Exception e (say (str (.Message e) "; "))))
            (try (b/size 1) (catch System.Exception e (say (.Message e))))
            """);
        Assert.Equal((0, ""), (code, errors));
        Assert.Contains("missing square", log);
        Assert.Contains("missing dot", log);
    }

    [Fact]
    public void Two_modules_may_give_a_case_the_same_name()
    {
        Module("a.lsp", "a", "f", Shapes + " (define (f) (match (circle 2) (circle r) r (square s) s))");
        Module("b.lsp", "b", "f", "(defunion drawing (circle x y)) (define (f) (match (circle 3 4) (circle x y) (+ x y)))");
        Assert.Equal((0, "27", ""), Run("(require \"a.lsp\" :as a) (require \"b.lsp\" :as b) (say (a/f)) (say (b/f))"));
    }

    [Theory]
    [InlineData(":as s", "s/")]
    [InlineData(":refer (circle circle? circle-radius square square? square-side)", "")]
    public void A_required_unions_cases_are_checked_however_they_are_named(string how, string prefix)
    {
        Module("a.lsp", "a", "circle circle? circle-radius square square? square-side", Shapes);
        var (code, log, errors) = Run($"""
            (require "a.lsp" {how})
            (define (f x) (match x ({prefix}circle r) r))
            (try (f ({prefix}circle 1)) (catch System.Exception e (say (.Message e))))
            """);
        Assert.Equal((0, ""), (code, errors));
        Assert.StartsWith("match: not exhaustive, missing square", log);
    }

    [Fact]
    public void Two_modules_with_a_record_of_the_same_name_each_match_their_own_fields()
    {
        Module("a.lsp", "a", "f", "(defrecord item (name)) (define (f) (match (item 1) (item n) n))");
        Module("b.lsp", "b", "f", "(defrecord item (name price)) (define (f) (match (item 2 3) (item n p) (+ n p)))");
        Assert.Equal((0, "15", ""), Run("(require \"a.lsp\" :as a) (require \"b.lsp\" :as b) (say (a/f)) (say (b/f))"));
    }

    [Fact]
    public void Two_modules_may_define_the_same_name()
    {
        Module("a.lsp", "a", "f", "(define (helper) \"A\") (define (f) (helper))");
        Module("b.lsp", "b", "f", "(define (helper) \"B\") (define (f) (helper))");
        Assert.Equal((0, "AB", ""), Run("(require \"a.lsp\" :as a) (require \"b.lsp\" :as b) (say (a/f)) (say (b/f))"));
    }

    [Fact]
    public void A_function_keeps_the_private_names_of_its_module()
    {
        Module("s.lsp", "m", "make", "(define secret 7) (define (make) (lambda () secret))");
        Assert.Equal((0, "7", ""), Run("(require \"s.lsp\" :as s) (define secret 1) (say ((s/make)))"));
    }

    [Fact]
    public void A_module_may_export_a_name_that_shadows_a_core_one_and_refer_takes_it()
    {
        Module("s.lsp", "m", "first", "(define (first x) \"mine\")");
        Assert.Equal((0, "mine", ""), Run("(require \"s.lsp\" :refer (first)) (say (first '(1 2)))"));
    }

    [Fact]
    public void A_name_a_module_shadows_is_core_s_where_it_is_not_referred()
    {
        Module("s.lsp", "m", "first", "(define (first x) \"mine\")");
        Assert.Equal((0, "1mine", ""), Run("(require \"s.lsp\" :as s) (say (first '(1 2))) (say (s/first '(1 2)))"));
    }

    [Fact]
    public void A_module_that_shadows_a_core_name_uses_its_own_inside_and_core_s_elsewhere()
    {
        Module("s.lsp", "m", "first twice", "(define (first x) \"mine\") (define (twice x) (first x))");
        Assert.Equal((0, "mine1", ""), Run("(require \"s.lsp\" :as s) (say (s/twice '(1 2))) (say (first '(1 2)))"));
    }

    [Fact]
    public void Refer_binds_the_bare_name()
    {
        Module("s.lsp", "m", "a b", "(define (a) \"a\") (define (b) \"b\")");
        Assert.Equal((0, "ab", ""), Run("(require \"s.lsp\" :refer (a b)) (say (a)) (say (b))"));
    }

    [Fact]
    public void Referring_a_name_that_is_already_bound_differently_is_an_error()
    {
        Module("s.lsp", "m", "a", "(define (a) 1)");
        var (code, _, errors) = Run("(define (a) 2) (require \"s.lsp\" :refer (a))");
        Assert.Equal(1, code);
        Assert.Contains("a is already defined", errors);
    }

    [Fact]
    public void Rename_gives_a_referred_name_another_name()
    {
        Module("s.lsp", "m", "a", "(define (a) \"x\")");
        Assert.Equal((0, "x", ""), Run("(require \"s.lsp\" :refer (a) :rename ((a b))) (say (b))"));
    }

    [Fact]
    public void A_module_is_evaluated_once_however_often_it_is_required()
    {
        Module("s.lsp", "m", "a", "(say \"loaded\") (define (a) 1)");
        Assert.Equal((0, "loaded1", ""),
            Run("(require \"s.lsp\" :as one) (require \"s.lsp\" :as two) (say (two/a))"));
    }

    [Fact]
    public void Exporting_a_name_the_module_does_not_define_is_an_error()
    {
        Module("s.lsp", "m", "missing");
        var (code, _, errors) = Run("(require \"s.lsp\" :as s)");
        Assert.Equal(1, code);
        Assert.Contains("m exports missing, which it does not define", errors);
    }

    [Fact]
    public void Two_files_may_not_declare_the_same_module_name()
    {
        Module("a.lsp", "same", "");
        Module("b.lsp", "same", "");
        var (code, _, errors) = Run("(require \"a.lsp\") (require \"b.lsp\")");
        Assert.Equal(1, code);
        Assert.Contains("module same is already declared by", errors);
    }

    [Fact]
    public void Module_must_be_the_first_form_of_a_file()
    {
        _folder.Write("s.lsp", "(define a 1)\n(module m (export a))");
        var (code, _, errors) = Run("(require \"s.lsp\")");
        Assert.Equal(1, code);
        Assert.Contains("module must be the first form of a file", errors);
    }

    [Fact]
    public void A_file_that_is_not_a_module_cannot_be_given_an_alias()
    {
        _folder.Write("s.lsp", "(define a 1)");
        var (code, _, errors) = Run("(require \"s.lsp\" :as s)");
        Assert.Equal(1, code);
        Assert.Contains("is not a module", errors);
    }

    [Fact]
    public void A_file_that_is_not_a_module_still_defines_into_the_global_scope()
    {
        _folder.Write("s.lsp", "(define a 1)");
        Assert.Equal((0, "1", ""), Run("(require \"s.lsp\") (say a)"));
    }

    [Fact]
    public void A_module_is_loaded_with_require_not_load()
    {
        Module("s.lsp", "m", "");
        var (code, _, errors) = Run("(load \"s.lsp\")");
        Assert.Equal(1, code);
        Assert.Contains("is a module", errors);
    }

    [Fact]
    public void A_module_can_require_another_module()
    {
        Module("inner.lsp", "inner", "v", "(define (v) \"in\")");
        Module("outer.lsp", "outer", "w", "(require \"inner.lsp\" :as i) (define (w) (i/v))");
        Assert.Equal((0, "in", ""), Run("(require \"outer.lsp\" :as o) (say (o/w))"));
    }

    private const string Todo = "(defclass Todo (property Id int))";

    [Fact]
    public void A_class_is_in_the_namespace_of_its_module()
    {
        Module("t.lsp", "acme.todos", "Todo", Todo);
        Assert.Equal((0, "acme.todos", ""),
            Run("(require \"t.lsp\" :as t) (say (.Namespace (.GetType (new t/Todo 1))))"));
    }

    [Fact]
    public void An_interface_is_in_the_namespace_of_its_module_and_can_be_implemented()
    {
        Module("s.lsp", "acme.shapes", "IShape Square",
            "(definterface IShape (Sides (this) int)) (defclass Square (:implements IShape (Sides (this) 4)))");
        Assert.Equal((0, "acme.shapes 4", ""), Run(
            "(require \"s.lsp\" :as s) (define x (cast s/IShape (new s/Square))) " +
            "(say (.Namespace (.GetType (new s/Square)))) (say \" \") (say (.Sides x))"));
    }

    [Fact]
    public void Two_modules_may_define_a_class_of_the_same_name()
    {
        Module("a.lsp", "a", "Todo", Todo);
        Module("b.lsp", "b", "Todo", Todo);
        Assert.Equal((0, "a.Todo b.Todo", ""), Run(
            "(require \"a.lsp\" :as a) (require \"b.lsp\" :as b) " +
            "(say (.FullName (.GetType (new a/Todo 1)))) (say \" \") (say (.FullName (.GetType (new b/Todo 1))))"));
    }

    [Fact]
    public void A_class_of_a_file_that_is_not_a_module_keeps_the_default_namespace()
    {
        _folder.Write("t.lsp", Todo);
        Assert.Equal((0, "LispishDefined", ""), Run("(require \"t.lsp\") (say (.Namespace (.GetType (new Todo 1))))"));
    }

    [Fact]
    public void An_exported_class_can_be_referred_to_by_its_own_name()
    {
        Module("t.lsp", "m", "Todo", Todo);
        Assert.Equal((0, "3", ""), Run("(require \"t.lsp\" :refer (Todo)) (say (.Id (new Todo 3)))"));
    }

    [Fact]
    public void A_class_that_is_not_exported_is_private()
    {
        Module("t.lsp", "m", "", Todo);
        var (code, _, errors) = Run("(require \"t.lsp\" :as t) (new t/Todo 1)");
        Assert.Equal(1, code);
        Assert.Contains("Todo", errors);
    }

    [Fact]
    public void An_exported_class_has_static_methods_through_the_alias()
    {
        Module("t.lsp", "m", "Calc", "(defclass Calc (static Add ((a int) (b int)) int (+ a b)))");
        Assert.Equal((0, "5", ""), Run("(require \"t.lsp\" :as t) (say (t/Calc:Add 2 3))"));
    }

    [Fact]
    public void An_exported_macro_can_use_a_private_helper_when_expanded_elsewhere()
    {
        Module("m.lsp", "acme.macros", "twice",
            "(define (helper x) (* 2 x)) (defmacro twice (x) `(helper ,x))");
        Assert.Equal((0, "6", ""), Run("(require \"m.lsp\" :as m) (say (.ToString (m/twice 3)))"));
    }

    [Fact]
    public void An_exported_record_works_through_alias_and_refer()
    {
        Module("r.lsp", "acme.shapes", "point point? point-x", "(defrecord point (x y))");
        Assert.Equal((0, "3True", ""), Run(
            "(require \"r.lsp\" :as r) (define p (r/point 3 4)) (say (.ToString (r/point-x p))) (say (.ToString (r/point? p)))"));
    }

    [Fact]
    public void A_macro_asks_whether_a_name_is_a_type_where_it_is_called()
    {
        Module("t.lsp", "acme.types", "f g",
            "(import System.Text.StringBuilder :as SB) (defmacro kind (x) (if (type-name? x) \"type\" \"value\")) " +
            "(define (f) (kind SB)) (define (g) (kind nothing-like-a-type))");
        Assert.Equal((0, "typevalue", ""), Run("(require \"t.lsp\" :as t) (say (t/f)) (say (t/g))"));
    }

    [Fact]
    public void Modules_lists_the_names_of_the_modules_loaded()
    {
        Module("a.lsp", "acme.b", "x", "(define x 1)");
        Module("b.lsp", "acme.a", "y", "(define y 1)");
        Assert.Equal((0, "acme.aacme.b", ""), Run(
            "(require \"a.lsp\" :as a) (require \"b.lsp\" :as b) (say (.ToString (first (modules)))) (say (.ToString (first (rest (modules)))))"));
    }

    [Fact]
    public void The_repl_can_work_inside_a_module_and_leave_it()
    {
        Module("m.lsp", "acme.m", "pub", "(define (pub) 1) (define secret 42)");
        var output = new StringWriter();
        using var evaluator = new Evaluator();
        evaluator.Eval(Parser.ParseAll($"(require \"{Path.Combine(_folder.Path, "m.lsp")}\" :as m)")[0]);
        Repl.Run(new StringReader("secret\n(in-module acme.m)\nsecret\n(define extra 7)\n(in-module)\nextra\n"), output, evaluator);
        var text = output.ToString();
        Assert.Contains("42", text);
        Assert.Contains("nothing is named extra", text);
        Assert.Contains("nothing is named secret", text);
    }

    [Fact]
    public void A_module_can_be_required_by_its_name()
    {
        Module("acme/strings.lsp", "acme.strings", "one", "(define (one) 1)");
        Assert.Equal((0, "1", ""), Run("(require acme.strings :as s) (say (.ToString (s/one)))"));
    }

    [Fact]
    public void A_module_required_by_name_is_found_from_the_folder_of_the_file_requiring_it()
    {
        Module("acme/strings.lsp", "acme.strings", "one", "(define (one) 1)");
        _folder.Write("acme/user.lsp", "(module acme.user (export two))\n(require acme.strings :as s)\n(define (two) (+ 1 (s/one)))");
        Assert.Equal((0, "2", ""), Run("(require \"acme/user.lsp\" :as u) (say (.ToString (u/two)))"));
    }

    [Fact]
    public void A_module_that_cannot_be_found_by_name_says_where_it_looked()
    {
        var (code, _, errors) = Run("(require acme.missing :as s)");
        Assert.Equal(1, code);
        Assert.Contains("acme/missing.lsp", errors);
    }

    [Fact]
    public void Reload_evaluates_the_file_again()
    {
        Module("c.lsp", "acme.c", "n", "(define (n) 1)");
        var path = Path.Combine(_folder.Path, "c.lsp").Replace("\\", "/");
        Assert.Equal((0, "12", ""), Run(
            "(require \"c.lsp\" :as c) (say (.ToString (c/n)))" +
            $"(System.IO.File:WriteAllText \"{path}\" \"(module acme.c (export n))(define (n) 2)\")" +
            "(require \"c.lsp\" :as c :reload true) (say (.ToString (c/n)))"));
    }
}
