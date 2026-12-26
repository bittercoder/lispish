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
}
