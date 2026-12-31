namespace Lispish.Tests;

/// <summary>
/// Lispish libraries in packages: what a project that references one can require and call. The packages here are made
/// by <see cref="LibraryFixture"/>; LibraryPackTests packs real ones.
/// </summary>
[TestClass(DisableParallelization = true)]
public sealed class LibraryTests : IDisposable
{
    private readonly ScriptFolder _folder = new();

    // Package ids are loaded once in a process, so each test has its own.
    private readonly string _id = "L" + Guid.NewGuid().ToString("N")[..8];

    public void Dispose()
    {
        Packages.Forget(_id);
        _folder.Dispose();
    }

    // What is written as acme. in a test is the start of the names of its packages' modules, which are in lower case.
    private string Own(string written) => written.Replace("acme.", _id.ToLowerInvariant() + ".")
        .Replace("acme/", _id.ToLowerInvariant() + "/").Replace("acme\\", _id.ToLowerInvariant() + "\\");

    private TestLibrary Library(string suffix, params (string Name, string Text)[] files) =>
        new($"{_id}.{suffix}", files.ToDictionary(f => Own(f.Name), f => Own(f.Text)));

    // typed is evaluated after the program as text in no file, as the REPL's entries are.
    private (int Code, string Output, string Errors) Run(
        string main, IReadOnlyList<TestLibrary> libraries, IReadOnlyList<TestLibrary>? listed = null,
        string? typed = null)
    {
        var references = (listed ?? libraries).Select(l => (l.Id, l.Version)).ToArray();
        _folder.Write("app/project.lsp", $"""
            (project app
              (:lispish "{LispishVersion.Current}")
              (:packages {string.Join(' ', references.Select(p => $"(\"{p.Id}\" \"{p.Version}\")"))})
              (:main "app.lsp"))
            """);
        _folder.Write("app/app.lsp", Own(main));
        var folder = Path.Combine(_folder.Path, "app");
        LibraryFixture.Restored(folder, references, [.. libraries]);

        var output = new StringWriter();
        var errors = new StringWriter();
        using var evaluator = new Evaluator();
        evaluator.Define("say", args =>
        {
            output.Write(args[0] is StringValue text ? text.Value : args[0].ToSyntax());
            return NilValue.Instance;
        });
        var code = Script.Run(folder, [], errors, evaluator);
        if (typed is not null) evaluator.EvalAll(Own(typed));
        return (code, output.ToString(), errors.ToString().ReplaceLineEndings("\n").TrimEnd());
    }

    private static string Strings =>
        """
        (module acme.strings (export shout twice))
        (defn shout [s] (str s "!"))
        (defmacro twice [x] `(str ~x ~x))
        """;

    [Fact]
    public void A_project_requires_a_module_of_a_package_it_lists()
    {
        var run = Run("""
            (require acme.strings :as s)
            (say (s/twice (s/shout "hi")))
            """, [Library("Strings", ("acme/strings.lsp", Strings))]);
        Assert.Equal((0, "hi!hi!", ""), run);
    }

    [Fact]
    public void A_module_is_found_whichever_separator_the_resource_has()
    {
        var run = Run("(require acme.strings :refer (shout)) (say (shout \"a\"))",
            [Library("Strings", ("acme\\strings.lsp", Strings))]);
        Assert.Equal((0, "a!", ""), run);
    }

    [Fact]
    public void A_module_requires_the_files_and_modules_of_its_package()
    {
        var run = Run("(require acme.one.a :refer (a)) (say (a))",
        [
            Library("One",
                ("acme/one/a.lsp", """
                    (module acme.one.a (export a))
                    (require acme.one.b :refer (b))
                    (require "inner/c.lsp" :refer (c))
                    (defn a [] (str (b) (c)))
                    """),
                ("acme/one/b.lsp", "(module acme.one.b (export b)) (defn b [] \"b\")"),
                ("acme/one/inner/c.lsp", "(module acme.one.inner.c (export c)) (defn c [] \"c\")"))
        ]);
        Assert.Equal((0, "bc", ""), run);
    }

    [Fact]
    public void A_file_of_the_program_comes_before_a_module_of_a_package()
    {
        _folder.Write(Own("app/acme/strings.lsp"), Own("(module acme.strings (export shout)) (defn shout [s] \"mine\")"));
        var run = Run("(require acme.strings :refer (shout)) (say (shout \"a\"))",
            [Library("Strings", ("acme/strings.lsp", Strings))]);
        Assert.Equal((0, "mine", ""), run);
    }

    [Fact]
    public void A_module_of_a_package_does_not_see_what_the_program_defines_or_its_files()
    {
        _folder.Write(Own("app/acme/helper.lsp"), Own("(module acme.macro.helper (export h)) (defn h [] 1)"));
        var package = Library("One", ("acme/one.lsp", """
            (module acme.one (export a b))
            (defn a [] (secret))
            (defn b [] 1)
            """));
        var run = Run("(defn secret [] 1) (require acme.one :refer (a)) (a)", [package]);
        Assert.Equal(1, run.Code);
        Assert.Contains("nothing is named secret", run.Errors);

        var other = Library("Two", ("acme/two.lsp", "(module acme.two (export z)) (require acme.helper) (def z 1)"));
        var hidden = Run("(require acme.two)", [other]);
        Assert.Equal(1, hidden.Code);
        Assert.Contains(Own("acme.helper"), hidden.Errors);
    }

    [Fact]
    public void An_error_in_a_package_is_shown_in_its_source()
    {
        var run = Run("(require acme.one :refer (a)) (a)",
            [Library("One", ("acme/one.lsp", "(module acme.one (export a))\n(defn a [] (+ 1 \"x\"))"))]);
        Assert.Equal(1, run.Code);
        Assert.Contains($"package:{_id}.One/1.0.0/{Own("acme/one.lsp")}:2:", run.Errors);
        Assert.Contains("(defn a [] (+ 1 \"x\"))", run.Errors);
    }

    [Fact]
    public void A_package_that_is_only_depended_on_is_for_the_packages_that_depend_on_it()
    {
        var words = Library("Words", ("acme/words.lsp", "(module acme.words (export w)) (defn w [] \"w\")"));
        var greet = Library("Greet", ("acme/greet.lsp",
            "(module acme.greet (export g)) (require acme.words :refer (w)) (defn g [] (w))")) with
        {
            Needs = [words.Id]
        };
        Assert.Equal((0, "w", ""),
            Run("(require acme.greet :refer (g)) (say (g))", [greet, words], listed: [greet]));

        var direct = Run("(require acme.words)", [greet, words], listed: [greet]);
        Assert.Equal(1, direct.Code);
        Assert.Contains("error: Package not listed", direct.Errors);
        Assert.Contains($"(\"{words.Id}\" \"1.0.0\")", direct.Errors);
    }

    [Fact]
    public void A_package_that_the_project_does_not_list_gives_nothing()
    {
        var loaded = Library("Loaded", ("acme/loaded.lsp", "(module acme.loaded (export x)) (def x 1)"));
        Assert.Equal(0, Run("(require acme.loaded)", [loaded]).Code);
        // The process has it loaded, and this program does not ask for it.
        var other = Run("(require acme.loaded)", [Library("Other", ("acme/other.lsp", "(module acme.other (export))"))]);
        Assert.Equal(1, other.Code);
        Assert.Contains(Own("no module file acme/loaded.lsp"), other.Errors);
    }

    [Fact]
    public void A_listed_package_s_extension_is_used_by_the_program_and_its_modules()
    {
        var package = Library("Greet", ("acme/greet.lsp",
            "(module acme.greet (export g)) (defn g [] (acme-greet \"Bob\"))")) with
        {
            Extensions = [typeof(GreetingExtension)]
        };
        var run = Run("(require acme.greet :refer (g)) (say (acme-greet \"Ada\")) (say (g))", [package]);
        Assert.Equal((0, "hello Adahello Bob", ""), run);
    }

    [Fact]
    public void An_extension_of_what_a_listed_package_depends_on_is_used()
    {
        var core = Library("Core") with { Extensions = [typeof(GreetingExtension)] };
        var package = Library("Greet", ("acme/greet.lsp",
            "(module acme.greet (export g)) (defn g [] (acme-greet \"Bob\"))")) with
        {
            Needs = [core.Id]
        };
        Assert.Equal((0, "hello Bob", ""), Run("(require acme.greet :refer (g)) (say (g))", [package, core], [package]));
    }

    [Fact]
    public void The_extension_of_a_package_that_is_not_listed_is_not_used()
    {
        var package = Library("Greet") with { Extensions = [typeof(GreetingExtension)] };
        Assert.Equal(0, Run("(say (acme-greet \"Ada\"))", [package]).Code);
        var other = Run("(acme-greet \"Ada\")", [Library("Other", ("acme/other.lsp", "(module acme.other (export))"))]);
        Assert.Equal(1, other.Code);
        Assert.Contains("nothing is named acme-greet", other.Errors);
    }

    [Theory]
    [InlineData(typeof(ReservedFunctionExtension), "lispish.mine starts lispish., which is reserved for Lispish")]
    [InlineData(typeof(ReservedSourceExtension), "lispish.mine starts lispish., which is reserved for Lispish")]
    [InlineData(typeof(ReservedNameExtension), "the extension is named lispish.mine, and names that start lispish.")]
    [InlineData(typeof(ReservedModuleExtension), "module must be the first form of a file")]
    [InlineData(typeof(NotAnExtension), "names NotAnExtension as an extension, which is not a class")]
    [InlineData(typeof(FailingExtension), "the extension FailingExtension of")]
    public void An_extension_that_cannot_be_used_is_refused(Type extension, string said)
    {
        var run = Run("(say 1)", [Library("Bad") with { Extensions = [extension] }]);
        Assert.Equal((1, ""), (run.Code, run.Output));
        Assert.Contains("error: Packages could not be loaded", run.Errors);
        Assert.Contains(said, run.Errors);
    }

    [Theory]
    [InlineData("lispish/frames.lsp", "has the module lispish.frames, and names that start lispish. are reserved")]
    [InlineData("lispish.lsp", "and its modules are named after it")]
    public void A_package_cannot_take_a_lispish_name(string file, string? said)
    {
        var run = Run("(say 1)", [Library("Taker", (file, "(module x (export))"))]);
        Assert.Equal(said is null ? 0 : 1, run.Code);
        if (said is not null) Assert.Contains(said, run.Errors);
    }

    [Fact]
    public void A_module_of_a_package_has_the_name_it_is_required_by()
    {
        var run = Run("(require acme.one)", [Library("One", ("acme/one.lsp", "(module acme.other (export))"))]);
        Assert.Equal(1, run.Code);
        Assert.Contains("the file acme/one.lsp of the package", run.Errors.Replace(Own("acme/"), "acme/"));
        var bare = Run("(require acme.two)", [Library("Two", ("acme/two.lsp", "(def x 1)"))]);
        Assert.Equal(1, bare.Code);
        Assert.Contains("is not a module", bare.Errors);
    }

    [Fact]
    public void Two_listed_packages_cannot_have_one_module()
    {
        var run = Run("(say 1)",
        [
            Library("One", ("acme/one/a.lsp", "(module acme.one.a (export))")),
            Library("One.A", ("acme/one/a.lsp", "(module acme.one.a (export))"))
        ]);
        Assert.Equal(1, run.Code);
        Assert.Contains(Own("both have the module acme.one.a"), run.Errors);
    }

    [Theory]
    [InlineData("0.6", null)]
    [InlineData("0.6.0-rc.1", null)]
    [InlineData("0.5", "was made for Lispish 0.5, and Lispish 0.6 changed how code is written")]
    [InlineData("0.1.2", "was made for Lispish 0.1.2, and Lispish 0.6 changed how code is written")]
    [InlineData("99.0", "needs Lispish 99.0, and this is Lispish")]
    [InlineData("soon", "says that it needs Lispish \"soon\", which is not a version")]
    public void A_library_says_the_earliest_lispish_it_runs_on(string version, string? said)
    {
        var run = Run("(say 1)", [Library("Needs", ("acme/needs.lsp", "(module acme.needs (export))")) with { Lispish = version }]);
        Assert.Equal(said is null ? 0 : 1, run.Code);
        if (said is not null) Assert.Contains(said, run.Errors);
    }

    // What the package holds in C# is compiled, and runs as it did.
    [Fact]
    public void A_package_with_no_modules_loads_whatever_Lispish_it_was_made_for()
    {
        var run = Run("(System.Console:WriteLine 1)", [Library("Compiled") with { Lispish = "0.5" }]);
        Assert.Equal((0, ""), (run.Code, run.Errors));
    }

    [Fact]
    public void A_package_s_own_module_comes_before_one_of_a_package_it_depends_on()
    {
        var theirs = Library("Own.Util", ("acme/own/util.lsp", "(module acme.own.util (export u)) (defn u [] \"theirs\")"));
        var own = Library("Own",
            ("acme/own/util.lsp", "(module acme.own.util (export u)) (defn u [] \"own\")"),
            ("acme/own.lsp", "(module acme.own (export a)) (require acme.own.util :refer (u)) (defn a [] (u))")) with
        {
            Needs = [theirs.Id]
        };
        Assert.Equal((0, "own", ""), Run("(require acme.own :refer (a)) (say (a))", [own, theirs], listed: [own]));
    }

    [Fact]
    public void The_program_can_declare_a_module_name_that_a_package_uses_inside()
    {
        var package = Library("One",
            ("acme/one/util.lsp", "(module acme.one.util (export u)) (defn u [] \"theirs\")"),
            ("acme/one.lsp", "(module acme.one (export f)) (require acme.one.util :refer (u)) (defn f [] (u))"));
        _folder.Write(Own("app/acme/one/util.lsp"), Own("(module acme.one.util (export u)) (defn u [] \"mine\")"));
        var run = Run("""
            (require acme.one.util :as u)
            (require acme.one :as a)
            (say (str (u/u) (a/f)))
            """, [package]);
        Assert.Equal((0, "minetheirs", ""), run);
    }

    private static string Helpers =>
        """
        (module acme.macro.m (export with-helper loading))
        (defmacro with-helper [] `(require "helper.lsp" :refer (h)))
        (defmacro loading [] `(load "helper.lsp"))
        """;

    private static string Helper => "(module acme.macro.helper (export h)) (defn h [] \"helped\")";

    [Fact]
    public void A_macro_of_a_package_can_require_a_file_of_its_package_where_it_is_called()
    {
        var run = Run("(require acme.macro.m :refer (with-helper)) (with-helper) (say (h))",
            [Library("Macro", ("acme/macro/m.lsp", Helpers), ("acme/macro/helper.lsp", Helper))]);
        Assert.Equal((0, "helped", ""), run);
    }

    [Fact]
    public void A_macro_of_a_package_cannot_load_a_file_of_its_package_where_it_is_called()
    {
        var run = Run("(require acme.macro.m :refer (loading)) (loading)",
            [Library("Macro", ("acme/macro/m.lsp", Helpers), ("acme/macro/helper.lsp", Helper))]);
        Assert.Equal(1, run.Code);
        Assert.Contains("Load in a package", run.Errors);
    }

    [Fact]
    public void A_program_cannot_require_a_file_of_a_package_it_does_not_reference_by_its_path()
    {
        var loaded = Library("Loaded", ("acme/loaded/h.lsp", Helper.Replace("macro.helper", "loaded.h")));
        Assert.Equal(0, Run("(say 1)", [loaded]).Code);
        var run = Run($"(require \"package:{loaded.Id}/1.0.0/{Own("acme/loaded/h.lsp")}\")",
            [Library("Other", ("acme/other.lsp", "(module acme.other (export))"))]);
        Assert.Equal(1, run.Code);
        Assert.Contains("File of another package", run.Errors);
    }

    [Theory]
    [InlineData("(load {0})", "")]
    [InlineData("(defn-async go [] (await (System.Threading.Tasks.Task:Delay 1)) (load {0})) (await (go))", "")]
    [InlineData("(defmacro m [] `(load {0})) (m)", "")]
    [InlineData("(defmacro m [] `(load {0}))", "(m)")]
    [InlineData("(defmacro m [] `(require {0}))", "(m)")]
    public void A_file_of_a_package_cannot_reach_a_file_on_disk(string form, string called)
    {
        var secret = Path.Combine(_folder.Path, "secret.lsp").Replace('\\', '/');
        _folder.Write("secret.lsp", "(say \"read\")");
        foreach (var path in new[] { secret, "../../../../.." + secret })
        {
            var written = string.Format(form, new StringValue(path).ToSyntax());
            var name = "reach" + path.Length;
            var run = Run(called == "" ? $"(require acme.{name})" : $"(require acme.{name} :refer (m)) {called}",
                [Library(name, ($"acme/{name}.lsp",
                    $"(module acme.{name} (export {(called == "" ? "" : "m")})) {written}"))]);
            Assert.Equal((1, ""), (run.Code, run.Output));
            Assert.Contains("Path out of the package", run.Errors);
        }
    }

    [Fact]
    public void The_hint_for_a_name_that_a_package_s_module_exports_requires_the_module_by_name()
    {
        var run = Run("(require acme.strings :as s) (say (shout \"a\"))",
            [Library("Strings", ("acme/strings.lsp", Strings))]);
        Assert.Contains(Own("(require acme.strings"), run.Errors);
        Assert.DoesNotContain("\"package:", run.Errors);
    }

    [Theory]
    [InlineData(typeof(FailingExtension))]
    [InlineData(typeof(NotAnExtension))]
    public void A_package_whose_extension_failed_is_refused_again(Type extension)
    {
        var library = Library("Again" + extension.Name) with { Extensions = [extension] };
        var folder = Path.Combine(_folder.Path, "again");
        Directory.CreateDirectory(folder);
        LibraryFixture.Restored(folder, [(library.Id, library.Version)], library);
        Packages.AddRestored(Path.Combine(folder, ".lispish", "packages", Packages.MainAssembly),
            [(library.Id, library.Version)]);
        using var evaluator = new Evaluator();
        var first = Assert.Throws<PackageException>(() => evaluator.ReferencePackages([library.Id]));
        var second = Assert.Throws<PackageException>(() => evaluator.ReferencePackages([library.Id]));
        Assert.Equal((first.Message, first.Hint), (second.Message, second.Hint));
    }

    [Theory]
    [InlineData("Strings", "strings", null)]
    [InlineData("Strings", "strings/more", null)]
    [InlineData("Strings", "words", "strings/words")]
    [InlineData("Strings", "stringsmore", "strings/stringsmore")]
    [InlineData("Strings", "Strings/more", "strings/more")]
    public void A_package_s_modules_are_named_after_it(string suffix, string file, string? instead)
    {
        // The id's case does not matter, and its module names are in lower case.
        var prefix = _id.ToLowerInvariant();
        var module = $"{prefix}.{file.Replace('/', '.')}";
        var run = Run("(say 1)", [Library(suffix, ($"{prefix}/{file}.lsp", $"(module {module} (export))"))]);
        Assert.Equal(instead is null ? 0 : 1, run.Code);
        if (instead is null) return;
        Assert.Contains($"has the module {module}, and its modules are named after it: {prefix}.strings", run.Errors);
        Assert.Contains($"rename lispish/{prefix}/{file}.lsp to lispish/{prefix}/{instead}.lsp", run.Errors);
    }

    // Such a file gives no module that can be required, as a name's dots are folders.
    [Theory]
    [InlineData("strings", "strings")]
    [InlineData("strings.more", "strings/more")]
    public void A_package_s_file_named_with_dots_is_to_be_put_in_folders(string file, string instead)
    {
        var prefix = _id.ToLowerInvariant();
        var run = Run("(say 1)", [Library("Strings", ($"{prefix}.{file}.lsp", $"(module {prefix}.{file} (export))"))]);
        Assert.Equal(1, run.Code);
        Assert.Contains($"has the file lispish/{prefix}.{file}.lsp, and a module's dots are folders", run.Errors);
        Assert.Contains($"to rename lispish/{prefix}.{file}.lsp to lispish/{prefix}/{instead}.lsp.", run.Errors);
    }

    // A library whose macros require modules, and one that it depends on, which the program does not list.
    private IReadOnlyList<TestLibrary> Requiring() =>
    [
        Library("Front", ("acme/front.lsp", """
            (module acme.front (export from-behind from-self from-nowhere given))
            (defmacro from-behind [] `(require acme.behind :refer (h)))
            (defmacro from-self [] `(require acme.front.self :as self))
            (defmacro from-nowhere [] `(require acme.nowhere))
            (defmacro given [name] `(require ~name :refer (h)))
            """), ("acme/front/self.lsp", "(module acme.front.self (export s)) (defn s [] \"self\")")) with
        {
            Needs = [$"{_id}.Behind"]
        },
        Library("Behind", ("acme/behind.lsp", "(module acme.behind (export h)) (defn h [] \"behind\")"))
    ];

    [Theory]
    [InlineData("(from-behind) (say (h))", "behind")]
    [InlineData("(from-self) (say (self/s))", "self")]
    public void A_module_that_a_package_s_macro_names_is_found_from_the_package(string called, string said)
    {
        // A file of the program that has the name is not what the package means.
        _folder.Write(Own("app/acme/behind.lsp"), Own("(module acme.behind (export h)) (defn h [] \"mine\")"));
        var libraries = Requiring();
        var run = Run("(require acme.front :refer (from-behind from-self)) " + called,
            libraries, listed: [libraries[0]]);
        Assert.Equal((0, said, ""), run);
    }

    [Theory]
    [InlineData("acme.mine")]
    [InlineData("\"mine.lsp\"")]
    public void What_a_caller_gives_a_package_s_macro_to_require_is_found_from_the_caller(string given)
    {
        _folder.Write(Own("app/acme/mine.lsp"), Own("(module acme.mine (export h)) (defn h [] \"mine\")"));
        _folder.Write("app/mine.lsp", "(module mine (export h)) (defn h [] \"mine\")");
        var libraries = Requiring();
        var run = Run($"(require acme.front :refer (given)) (given {given}) (say (h))", libraries, listed: [libraries[0]]);
        Assert.Equal((0, "mine", ""), run);
    }

    [Fact]
    public void A_module_that_a_package_s_macro_names_and_the_package_has_not_is_refused()
    {
        _folder.Write(Own("app/acme/nowhere.lsp"), Own("(module acme.nowhere (export))"));
        var libraries = Requiring();
        var run = Run("(require acme.front :refer (from-nowhere)) (from-nowhere)", libraries, listed: [libraries[0]]);
        Assert.Equal(1, run.Code);
        Assert.Contains("Module not in the package", run.Errors);
    }

    [Fact]
    public void A_path_typed_in_no_file_to_a_package_s_macro_is_the_caller_s()
    {
        _folder.Write("app/mine.lsp", "(module mine (export h)) (defn h [] \"mine\")");
        var path = new StringValue(Path.Combine(_folder.Path, "app", "mine.lsp")).ToSyntax();
        var libraries = Requiring();
        var run = Run("(require acme.front :refer (given))", libraries, listed: [libraries[0]],
            typed: $"(given {path}) (say (h))");
        Assert.Equal((0, "mine", ""), run);
    }

    [Theory]
    [InlineData("(defn ask [] (given acme.caller.own) (h))")]
    [InlineData("(defmacro passing [] `(given acme.caller.own)) (defn ask [] (passing) (h))")]
    public void What_another_package_gives_a_package_s_macro_to_require_is_that_package_s(string asking)
    {
        var libraries = Requiring();
        var caller = Library("Caller",
            ("acme/caller.lsp", $"(module acme.caller (export ask)) (require acme.front :refer (given)) {asking}"),
            ("acme/caller/own.lsp", "(module acme.caller.own (export h)) (defn h [] \"caller's\")")) with
        {
            Needs = [libraries[0].Id]
        };
        var run = Run("(require acme.caller :refer (ask)) (say (ask))", [caller, .. libraries], listed: [caller]);
        Assert.Equal((0, "caller's", ""), run);
    }

    [Fact]
    public void A_name_that_a_caller_computes_is_the_caller_s()
    {
        _folder.Write(Own("app/acme/mine.lsp"), Own("(module acme.mine (export h)) (defn h [] \"mine\")"));
        var libraries = Requiring();
        var run = Run("""
            (require acme.front :refer (given))
            (defmacro ask [] `(given ~(symbol "acme.mine")))
            (ask)
            (say (h))
            """, libraries, listed: [libraries[0]]);
        Assert.Equal((0, "mine", ""), run);
    }

    [Theory]
    [InlineData("(from-inner) (say (h))", "behind")]
    [InlineData("(say (maybe false))", "none")]
    [InlineData("(say (count (data)))", "2")]
    [InlineData("(from-async) (say (h))", "behind")]
    public void A_name_that_a_package_s_template_holds_is_looked_up_when_its_require_runs(string called, string said)
    {
        var behind = Library("Behind", ("acme/behind.lsp", "(module acme.behind (export h)) (defn h [] \"behind\")"));
        var front = Library("Front", ("acme/front.lsp", """
            (module acme.front (export from-inner maybe data from-async))
            (defmacro from-inner [] (let [name `acme.behind] `(require ~name :refer (h))))
            (defmacro maybe [flag] `(if ~flag (require acme.nowhere) "none"))
            (defmacro data [] `'(require acme.nowhere))
            (defmacro from-async [] (let [name `acme.behind]
              `(require ~name :refer (h) :reload (await (System.Threading.Tasks.Task:FromResult false)))))
            """)) with
        {
            Needs = [behind.Id]
        };
        var run = Run($"(require acme.front :refer (from-inner maybe data from-async)) {called}", [front, behind],
            listed: [front]);
        Assert.Equal((0, said, ""), run);
    }

    [Fact]
    public void A_copy_of_a_package_is_made_again_whole_when_the_package_is_rebuilt()
    {
        TestLibrary Built(string said) => Library("Built", ("acme/built/a.lsp", "(module acme.built.a (export a))"),
            ("acme/built/b.lsp", $"; {said}"));

        var cache = Path.Combine(_folder.Path, "cache");
        Packages.TestCache.Value = cache;
        try
        {
            var first = Written(Built("one"), "first");
            var second = Written(Built("two"), "second");
            Assert.NotEqual(first, second);
            var beside = Path.Combine(Path.GetDirectoryName(second)!, "b.lsp");
            Assert.Equal("; two", File.ReadAllText(beside));
        }
        finally
        {
            Packages.TestCache.Value = null;
        }

        // The file asked for is the same both times, and only the one beside it has changed.
        string Written(TestLibrary library, string project)
        {
            var folder = Path.Combine(_folder.Path, project);
            Directory.CreateDirectory(folder);
            LibraryFixture.Restored(folder, [(library.Id, library.Version)], library);
            var read = Packages.ReadRestored(
                Path.Combine(folder, ".lispish", "packages", Packages.MainAssembly))[library.Id];
            return PackagePath.Materialize(read.PathOf(Own("acme/built/a.lsp")));
        }
    }

    [Fact]
    public void A_copy_that_was_left_part_written_is_written_again()
    {
        InCopyCache(Library("Cut", ("acme/cut.lsp", "(module acme.cut (export a))")), path =>
        {
            var written = PackagePath.Materialize(path);
            File.WriteAllText(written, "(mod");
            Assert.Equal(Own("(module acme.cut (export a))"), File.ReadAllText(PackagePath.Materialize(path)));
        });
    }

    [Fact]
    public void A_copy_that_many_ask_for_at_once_is_whole_for_each()
    {
        var text = "; " + new string('x', 4_000_000);
        InCopyCache(Library("Many", ("acme/many.lsp", text)), path =>
        {
            for (var round = 0; round < 20; round++)
            {
                Packages.TestCache.Value = Path.Combine(_folder.Path, "round" + round);
                Parallel.For(0, 32, new ParallelOptions { MaxDegreeOfParallelism = 16 },
                    _ => Assert.Equal(text.Length, File.ReadAllText(PackagePath.Materialize(path)).Length));
            }
        });
    }

    // Restores the library, and runs with a cache of its own for the path of its first file.
    private void InCopyCache(TestLibrary library, Action<string> run)
    {
        var folder = Path.Combine(_folder.Path, "copies");
        Directory.CreateDirectory(folder);
        LibraryFixture.Restored(folder, [(library.Id, library.Version)], library);
        var read = Packages.ReadRestored(
            Path.Combine(folder, ".lispish", "packages", Packages.MainAssembly))[library.Id];
        Packages.TestCache.Value = Path.Combine(_folder.Path, "cache");
        try
        {
            run(read.PathOf(library.Files.Keys.First()));
        }
        finally
        {
            Packages.TestCache.Value = null;
        }
    }
}
