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

    private TestLibrary Library(string suffix, params (string Name, string Text)[] files) =>
        new($"{_id}.{suffix}", files.ToDictionary(f => f.Name, f => f.Text));

    private (int Code, string Output, string Errors) Run(
        string main, IReadOnlyList<TestLibrary> libraries, IReadOnlyList<TestLibrary>? listed = null)
    {
        var references = (listed ?? libraries).Select(l => (l.Id, l.Version)).ToArray();
        _folder.Write("app/project.lsp", $"""
            (project app
              (:lispish "{LispishVersion.Current}")
              (:packages {string.Join(' ', references.Select(p => $"(\"{p.Id}\" \"{p.Version}\")"))})
              (:main "app.lsp"))
            """);
        _folder.Write("app/app.lsp", main);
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
        return (code, output.ToString(), errors.ToString().ReplaceLineEndings("\n").TrimEnd());
    }

    private static string Strings =>
        """
        (module acme.strings (export shout twice))
        (define (shout s) (str s "!"))
        (defmacro twice (x) `(str ,x ,x))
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
        var run = Run("(require acme.a :refer (a)) (say (a))",
        [
            Library("One",
                ("acme/a.lsp", """
                    (module acme.a (export a))
                    (require acme.b :refer (b))
                    (require "inner/c.lsp" :refer (c))
                    (define (a) (str (b) (c)))
                    """),
                ("acme/b.lsp", "(module acme.b (export b)) (define (b) \"b\")"),
                ("acme/inner/c.lsp", "(module acme.inner.c (export c)) (define (c) \"c\")"))
        ]);
        Assert.Equal((0, "bc", ""), run);
    }

    [Fact]
    public void A_file_of_the_program_comes_before_a_module_of_a_package()
    {
        _folder.Write("app/acme/strings.lsp", "(module acme.strings (export shout)) (define (shout s) \"mine\")");
        var run = Run("(require acme.strings :refer (shout)) (say (shout \"a\"))",
            [Library("Strings", ("acme/strings.lsp", Strings))]);
        Assert.Equal((0, "mine", ""), run);
    }

    [Fact]
    public void A_module_of_a_package_does_not_see_what_the_program_defines_or_its_files()
    {
        _folder.Write("app/acme/helper.lsp", "(module acme.helper (export h)) (define (h) 1)");
        var package = Library("One", ("acme/a.lsp", """
            (module acme.a (export a b))
            (define (a) (secret))
            (define (b) 1)
            """));
        var run = Run("(define (secret) 1) (require acme.a :refer (a)) (a)", [package]);
        Assert.Equal(1, run.Code);
        Assert.Contains("nothing is named secret", run.Errors);

        var other = Library("Two", ("acme/z.lsp", "(module acme.z (export z)) (require acme.helper) (define z 1)"));
        var hidden = Run("(require acme.z)", [other]);
        Assert.Equal(1, hidden.Code);
        Assert.Contains("acme.helper", hidden.Errors);
    }

    [Fact]
    public void An_error_in_a_package_is_shown_in_its_source()
    {
        var run = Run("(require acme.a :refer (a)) (a)",
            [Library("One", ("acme/a.lsp", "(module acme.a (export a))\n(define (a) (+ 1 \"x\"))"))]);
        Assert.Equal(1, run.Code);
        Assert.Contains($"package:{_id}.One/1.0.0/acme/a.lsp:2:", run.Errors);
        Assert.Contains("(define (a) (+ 1 \"x\"))", run.Errors);
    }

    [Fact]
    public void A_package_that_is_only_depended_on_is_for_the_packages_that_depend_on_it()
    {
        var words = Library("Words", ("acme/words.lsp", "(module acme.words (export w)) (define (w) \"w\")"));
        var greet = Library("Greet", ("acme/greet.lsp",
            "(module acme.greet (export g)) (require acme.words :refer (w)) (define (g) (w))")) with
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
        var loaded = Library("Loaded", ("acme/loaded.lsp", "(module acme.loaded (export x)) (define x 1)"));
        Assert.Equal(0, Run("(require acme.loaded)", [loaded]).Code);
        // The process has it loaded, and this program does not ask for it.
        var other = Run("(require acme.loaded)", [Library("Other", ("acme/o.lsp", "(module acme.o (export))"))]);
        Assert.Equal(1, other.Code);
        Assert.Contains("no module file acme/loaded.lsp", other.Errors);
    }

    [Fact]
    public void A_listed_package_s_extension_is_used_by_the_program_and_its_modules()
    {
        var package = Library("Greet", ("acme/g.lsp",
            "(module acme.g (export g)) (define (g) (acme-greet \"Bob\"))")) with
        {
            Extensions = [typeof(GreetingExtension)]
        };
        var run = Run("(require acme.g :refer (g)) (say (acme-greet \"Ada\")) (say (g))", [package]);
        Assert.Equal((0, "hello Adahello Bob", ""), run);
    }

    [Fact]
    public void An_extension_of_what_a_listed_package_depends_on_is_used()
    {
        var core = Library("Core") with { Extensions = [typeof(GreetingExtension)] };
        var package = Library("Greet", ("acme/g.lsp",
            "(module acme.g (export g)) (define (g) (acme-greet \"Bob\"))")) with
        {
            Needs = [core.Id]
        };
        Assert.Equal((0, "hello Bob", ""), Run("(require acme.g :refer (g)) (say (g))", [package, core], [package]));
    }

    [Fact]
    public void The_extension_of_a_package_that_is_not_listed_is_not_used()
    {
        var package = Library("Greet") with { Extensions = [typeof(GreetingExtension)] };
        Assert.Equal(0, Run("(say (acme-greet \"Ada\"))", [package]).Code);
        var other = Run("(acme-greet \"Ada\")", [Library("Other", ("acme/o.lsp", "(module acme.o (export))"))]);
        Assert.Equal(1, other.Code);
        Assert.Contains("nothing is named acme-greet", other.Errors);
    }

    [Theory]
    [InlineData(typeof(ReservedFunctionExtension), "lispish.mine starts lispish., which is reserved for Lispish")]
    [InlineData(typeof(ReservedSourceExtension), "lispish.mine starts lispish., which is reserved for Lispish")]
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
    [InlineData("lispish.lsp", null)]
    public void A_package_cannot_take_a_lispish_name(string file, string? said)
    {
        var run = Run("(say 1)", [Library("Taker", (file, "(module x (export))"))]);
        Assert.Equal(said is null ? 0 : 1, run.Code);
        if (said is not null) Assert.Contains(said, run.Errors);
    }

    [Fact]
    public void A_module_of_a_package_has_the_name_it_is_required_by()
    {
        var run = Run("(require acme.a)", [Library("One", ("acme/a.lsp", "(module acme.other (export))"))]);
        Assert.Equal(1, run.Code);
        Assert.Contains("the file acme/a.lsp of the package", run.Errors);
        var bare = Run("(require acme.b)", [Library("Two", ("acme/b.lsp", "(define x 1)"))]);
        Assert.Equal(1, bare.Code);
        Assert.Contains("is not a module", bare.Errors);
    }

    [Fact]
    public void Two_listed_packages_cannot_have_one_module()
    {
        var run = Run("(say 1)",
        [
            Library("One", ("acme/a.lsp", "(module acme.a (export))")),
            Library("Two", ("acme/a.lsp", "(module acme.a (export))"))
        ]);
        Assert.Equal(1, run.Code);
        Assert.Contains("both have the module acme.a", run.Errors);
    }

    [Theory]
    [InlineData("0.1", null)]
    [InlineData("99.0", "needs Lispish 99.0, and this is Lispish")]
    [InlineData("soon", "says that it needs Lispish \"soon\", which is not a version")]
    public void A_library_says_the_earliest_lispish_it_runs_on(string version, string? said)
    {
        var run = Run("(say 1)", [Library("Needs", ("acme/n.lsp", "(module acme.n (export))")) with { Lispish = version }]);
        Assert.Equal(said is null ? 0 : 1, run.Code);
        if (said is not null) Assert.Contains(said, run.Errors);
    }

    [Fact]
    public void A_package_s_own_module_comes_before_one_of_a_package_it_depends_on()
    {
        var theirs = Library("Theirs", ("acme/util.lsp", "(module acme.util (export u)) (define (u) \"theirs\")"));
        var own = Library("Own",
            ("acme/util.lsp", "(module acme.util (export u)) (define (u) \"own\")"),
            ("acme/a.lsp", "(module acme.a (export a)) (require acme.util :refer (u)) (define (a) (u))")) with
        {
            Needs = [theirs.Id]
        };
        Assert.Equal((0, "own", ""), Run("(require acme.a :refer (a)) (say (a))", [own, theirs], listed: [own]));
    }

    [Fact]
    public void A_module_name_that_a_package_uses_inside_is_free_for_the_program_and_other_packages()
    {
        TestLibrary Inner(string name) => Library(name + "Inner",
            ("acme/util.lsp", $"(module acme.util (export u)) (define (u) \"{name}\")"));
        TestLibrary Outer(string name, TestLibrary inner) => Library(name,
            ($"acme/{name}.lsp", $"(module acme.{name} (export f)) (require acme.util :refer (u)) (define (f) (u))")) with
        {
            Needs = [inner.Id]
        };
        var (one, two) = (Inner("one"), Inner("two"));
        var (first, second) = (Outer("one", one), Outer("two", two));
        _folder.Write("app/acme/util.lsp", "(module acme.util (export u)) (define (u) \"mine\")");
        var run = Run("""
            (require acme.util :as u)
            (require acme.one :as a)
            (require acme.two :as b)
            (say (str (u/u) (a/f) (b/f)))
            """, [first, second, one, two], listed: [first, second]);
        Assert.Equal((0, "mineonetwo", ""), run);
    }

    private static string Helpers =>
        """
        (module acme.m (export with-helper loading))
        (defmacro with-helper () `(require "helper.lsp" :refer (h)))
        (defmacro loading () `(load "helper.lsp"))
        """;

    private static string Helper => "(module acme.helper (export h)) (define (h) \"helped\")";

    [Fact]
    public void A_macro_of_a_package_can_require_a_file_of_its_package_where_it_is_called()
    {
        var run = Run("(require acme.m :refer (with-helper)) (with-helper) (say (h))",
            [Library("Macro", ("acme/m.lsp", Helpers), ("acme/helper.lsp", Helper))]);
        Assert.Equal((0, "helped", ""), run);
    }

    [Fact]
    public void A_macro_of_a_package_cannot_load_a_file_of_its_package_where_it_is_called()
    {
        var run = Run("(require acme.m :refer (loading)) (loading)",
            [Library("Macro", ("acme/m.lsp", Helpers), ("acme/helper.lsp", Helper))]);
        Assert.Equal(1, run.Code);
        Assert.Contains("Load in a package", run.Errors);
    }

    [Fact]
    public void A_program_cannot_require_a_file_of_a_package_it_does_not_reference_by_its_path()
    {
        var loaded = Library("Loaded", ("acme/h.lsp", Helper));
        Assert.Equal(0, Run("(say 1)", [loaded]).Code);
        var run = Run($"(require \"package:{loaded.Id}/1.0.0/acme/h.lsp\")",
            [Library("Other", ("acme/o.lsp", "(module acme.o (export))"))]);
        Assert.Equal(1, run.Code);
        Assert.Contains("File of another package", run.Errors);
    }

    [Theory]
    [InlineData("(load {0})", "")]
    [InlineData("(define-async (go) (await (System.Threading.Tasks.Task:Delay 1)) (load {0})) (await (go))", "")]
    [InlineData("(defmacro m () `(load {0})) (m)", "")]
    [InlineData("(defmacro m () `(load {0}))", "(m)")]
    [InlineData("(defmacro m () `(require {0}))", "(m)")]
    public void A_file_of_a_package_cannot_reach_a_file_on_disk(string form, string called)
    {
        var secret = Path.Combine(_folder.Path, "secret.lsp").Replace('\\', '/');
        _folder.Write("secret.lsp", "(say \"read\")");
        foreach (var path in new[] { secret, "../../../../.." + secret })
        {
            var written = string.Format(form, new StringValue(path).ToSyntax());
            var run = Run(called == "" ? "(require acme.a)" : $"(require acme.a :refer (m)) {called}",
                [Library("Reach" + path.Length, ("acme/a.lsp",
                    $"(module acme.a (export {(called == "" ? "" : "m")})) {written}"))]);
            Assert.Equal((1, ""), (run.Code, run.Output));
            Assert.Contains("Path out of the package", run.Errors);
        }
    }

    [Fact]
    public void The_hint_for_a_name_that_a_package_s_module_exports_requires_the_module_by_name()
    {
        var run = Run("(require acme.strings :as s) (say (shout \"a\"))",
            [Library("Strings", ("acme/strings.lsp", Strings))]);
        Assert.Contains("(require acme.strings", run.Errors);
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

    [Fact]
    public void A_copy_of_a_package_is_made_again_whole_when_the_package_is_rebuilt()
    {
        TestLibrary Built(string said) => Library("Built", ("acme/a.lsp", "(module acme.a (export a))"),
            ("acme/b.lsp", $"; {said}"));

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
            return PackagePath.Materialize(read.PathOf("acme/a.lsp"));
        }
    }

    [Fact]
    public void A_copy_that_was_left_part_written_is_written_again()
    {
        InCopyCache(Library("Cut", ("acme/a.lsp", "(module acme.a (export a))")), path =>
        {
            var written = PackagePath.Materialize(path);
            File.WriteAllText(written, "(mod");
            Assert.Equal("(module acme.a (export a))", File.ReadAllText(PackagePath.Materialize(path)));
        });
    }

    [Fact]
    public void A_copy_that_many_ask_for_at_once_is_whole_for_each()
    {
        var text = "; " + new string('x', 4_000_000);
        InCopyCache(Library("Many", ("acme/a.lsp", text)), path =>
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
