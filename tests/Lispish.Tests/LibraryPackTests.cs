namespace Lispish.Tests;

/// <summary>
/// Libraries packed by the SDK, as their authors pack them, and projects that restore, run, check, test and publish
/// with them.
/// </summary>
public class LibraryPackTests(Feed feed) : IClassFixture<Feed>
{
    private string Words => $"{feed.Id}.Phrases";
    private string Greet => $"{feed.Id}.Greet";
    // Module names are in lower case, whatever case the package's id has.
    private string Prefix => feed.Id.ToLowerInvariant();
    private string Module => $"{Prefix}.greet";

    private void PackBoth()
    {
        // One with no C# at all, and one with an extension, which depends on the first.
        feed.PackLibrary(Words, "1.0.0",
        [
            ($"{Prefix}/phrases.lsp", $$"""
                (module {{Prefix}}.phrases (export hello unless-empty))
                (define (hello) "hello")
                (defmacro unless-empty (text body)
                  (declare (shape text body))
                  `(if (= ,text "") "" ,body))
                """)
        ]);
        feed.PackLibrary(Greet, "1.0.0",
            [
                ($"{Prefix}/greet.lsp", $$"""
                    (module {{Module}} (export greet))
                    (require {{Prefix}}.phrases :refer (hello))
                    (require "greet/text/join.lsp" :refer (join))
                    (define (greet name) (join (hello) (shouted name)))
                    """),
                ($"{Prefix}/greet/text/join.lsp",
                    $"(module {Prefix}.greet.text.join (export join)) (define (join a b) (str a \" \" b))")
            ],
            code: $$"""
                using Lispish;
                [assembly: LispishExtension(typeof({{feed.Id}}.Shouting), "shouted")]
                [assembly: System.Reflection.AssemblyMetadata("Lispish", "0.1")]
                namespace {{feed.Id}};
                public sealed class Shouting : ILispishExtension
                {
                    public string Name => "{{feed.Id}}";
                    public void Register(LispishRegistrar lispish) => lispish.Function("shouted",
                        args => new StringValue(((StringValue)args[0]).Value.ToUpperInvariant()), "name", "Shouts.");
                }
                """,
            references: $"<PackageReference Include=\"{Words}\" Version=\"1.0.0\" />");
    }

    [PackageFact]
    public void A_project_uses_packed_libraries_and_publishes_with_them()
    {
        PackBoth();
        feed.Write("app/project.lsp", $"""
            (project app
              (:lispish "{LispishVersion.Current}")
              (:packages ("{Greet}" "1.0.0"))
              (:main "app.lsp"))
            """);
        feed.Write("app/app.lsp", $"""
            (require {Module} :as g)
            (System.Console:WriteLine (g/greet "Ada"))
            """);
        feed.Write("app/tests/greet.lsp", $"""
            (require lispish.testing :refer (deftest is))
            (require {Module} :refer (greet))
            (deftest "greets" (is (= "hello ADA" (greet "Ada"))))
            """);

        Assert.Equal(0, feed.Lispish("app", ["restore"]).Code);
        var noSdk = new (string, string)[]
        {
            ("DOTNET_HOST_PATH", Path.Combine(feed.Path, "no-dotnet-here")),
            ("LISPISH_PACKAGE_CACHE", Path.Combine(feed.Path, "library-cache"))
        };
        Assert.Equal((0, "hello ADA", ""), feed.Lispish("app", ["."], noSdk));
        Assert.Equal((0, "1 test passed.", ""), feed.Lispish("app", ["test"], noSdk));
        var (code, output, errors) = feed.Lispish("app", ["check"], noSdk);
        Assert.Equal((0, "Checked 2 files: no problems.", ""), (code, output, errors));

        var published = Path.Combine(feed.Path, "published");
        Assert.Equal(0, feed.Lispish("app", ["publish", "-o", published]).Code);
        Assert.Equal((0, "hello ADA", ""), feed.Lispish("published", ["."], noSdk));
        Assert.False(Directory.Exists(Path.Combine(feed.Path, "library-cache")));
    }

    [PackageFact]
    public void A_package_form_gives_a_script_the_library()
    {
        PackBoth();
        // In a process of its own, as what a process has loaded is restored along with what it asks for next, and the
        // other tests have feeds that do not have these.
        feed.Write("script/script.lsp", $"""
            (package "{Greet}" "1.0.0")
            (require {Module} :refer (greet))
            (System.Console:WriteLine (greet "Bob"))
            """);
        Assert.Equal((0, "hello BOB", ""), feed.Lispish("script", ["script.lsp"]));
    }

    [PackageFact]
    public void Restore_refuses_a_package_whose_modules_are_not_named_after_it()
    {
        var id = $"{feed.Id}.Astray";
        feed.PackLibrary(id, "1.0.0", [($"{Prefix}/elsewhere.lsp", $"(module {Prefix}.elsewhere (export))")]);
        feed.Write("astray/project.lsp", $"""
            (project app (:lispish "{LispishVersion.Current}") (:packages ("{id}" "1.0.0")) (:main "app.lsp"))
            """);
        feed.Write("astray/app.lsp", "(+ 1 2)");
        var (code, _, errors) = feed.Lispish("astray", ["restore"]);
        Assert.Equal(1, code);
        Assert.Contains($"its modules are named after it: {Prefix}.astray", errors);
        Assert.False(Directory.Exists(Path.Combine(feed.Path, "astray", ".lispish", "packages")));
        // Else what was refused would stay pinned.
        Assert.False(File.Exists(Path.Combine(feed.Path, "astray", "lispish.lock.json")));
    }

    [PackageFact]
    public void A_refused_package_leaves_the_lock_file_as_it_was()
    {
        var id = $"{feed.Id}.Turned";
        var module = $"{Prefix}.turned";
        feed.PackLibrary(id, "1.0.0", [($"{Prefix}/turned.lsp", $"(module {module} (export))")]);
        feed.PackLibrary(id, "2.0.0", [($"{Prefix}/elsewhere.lsp", $"(module {Prefix}.elsewhere (export))")]);
        void Listing(string version) => feed.Write("turned/project.lsp", $"""
            (project app (:lispish "{LispishVersion.Current}") (:packages ("{id}" "{version}")) (:main "app.lsp"))
            """);
        Listing("1.0.0");
        feed.Write("turned/app.lsp", "(+ 1 2)");
        Assert.Equal(0, feed.Lispish("turned", ["restore"]).Code);
        var lockFile = Path.Combine(feed.Path, "turned", "lispish.lock.json");
        var before = File.ReadAllText(lockFile);

        Listing("2.0.0");
        Assert.Equal(1, feed.Lispish("turned", ["restore"]).Code);

        Assert.Equal(before, File.ReadAllText(lockFile));
    }
}
