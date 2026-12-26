namespace Lispish;

/// <summary>
/// <c>lispish test</c>: runs the tests that a project keeps in its tests folder, or those of one file. A test is made
/// with <c>deftest</c> of the module lispish.testing. Each file has an evaluator of its own, and the program that the
/// project names is not run: a test requires what it tests.
/// </summary>
internal static class Testing
{
    public const string Folder = "tests";

    /// <summary>How the checks of a script are made into tests.</summary>
    public const string HowToWrite =
        "Require the tests module with (require lispish.testing :refer (deftest is)) and put each check in a test, "
        + "as in (deftest \"adds\" (is (= 3 (+ 1 2)))).";

    /// <summary>Returns the exit code: 0 only if there are tests and every one passes.</summary>
    /// <param name="make">What makes an evaluator, which a host that adds forms of its own gives.</param>
    public static int Run(
        string path, TextWriter output, TextWriter errors, bool color = false, Func<Evaluator>? make = null)
    {
        try
        {
            var (folder, files, give) = Files(path);
            return RunFiles(folder, files, give, output, errors, color, make);
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    /// <summary>Runs test files, as <see cref="Run"/> does once it has found them.</summary>
    /// <param name="folder">The folder that the files are named from.</param>
    /// <param name="give">What gives each evaluator the packages that the tests may require.</param>
    public static int RunFiles(string folder, IReadOnlyList<string> files, Action<Evaluator>? give, TextWriter output,
        TextWriter errors, bool color = false, Func<Evaluator>? make = null)
    {
        make ??= () => new Evaluator();
        try
        {
            int passed = 0, failed = 0, unloaded = 0, unseen = 0;
            // What runs in the background reports from its own threads.
            errors = TextWriter.Synchronized(errors);
            void Background(string said)
            {
                Interlocked.Increment(ref unseen);
                errors.WriteLine(said);
            }
            foreach (var file in files)
            {
                var name = Path.GetRelativePath(folder, file).Replace('\\', '/');
                void Failed(string what, Exception error)
                {
                    errors.WriteLine($"failed: {what}");
                    errors.WriteLine(DiagnosticRenderer.Render(Known(error), color));
                }

                using var evaluator = make();
                evaluator.DefineArguments([]);
                evaluator.UnseenFailed = Background;
                evaluator.ProcessCrashed = (pid, error) =>
                    Background($"Process {pid.ToSyntax()} crashed:\n{DiagnosticRenderer.Render(error, color)}");
                evaluator.UnhandledAsyncError = error =>
                    Background($"Unhandled error in an async function:\n{DiagnosticRenderer.Render(error, color)}");
                evaluator.UnhandledCallbackError = error =>
                    Background($"Unhandled error in a function that .NET called:\n{DiagnosticRenderer.Render(error, color)}");
                List<(string Name, SExprBase Body)> tests;
                try
                {
                    give?.Invoke(evaluator);
                    evaluator.EvalFile(file);
                    tests = Registered(evaluator);
                }
                catch (Exception e)
                {
                    Failed(name, e);
                    unloaded++;
                    continue;
                }

                foreach (var (test, body) in tests)
                {
                    try
                    {
                        // A test is an async function, so that it may await.
                        evaluator.Define("%test", _ => body);
                        evaluator.Eval(Parser.Parse("(await ((%test)))"));
                        passed++;
                    }
                    catch (Exception e)
                    {
                        Failed($"{name}: {test}", e);
                        failed++;
                    }
                }

                evaluator.Settle(TimeSpan.FromSeconds(2));
                evaluator.ReportUnseenFailures();
            }

            if (passed + failed + unloaded + unseen == 0)
            {
                var first = Path.GetRelativePath(folder, files[0]).Replace('\\', '/');
                throw EvalException.CommandLine("test: there are no tests: no file has a deftest", "No tests",
                    $"A check that stands alone, as in a script, is not counted: {first} has no deftest. {HowToWrite}");
            }
            output.WriteLine(Summary(passed, failed, unloaded)
                             + (unseen > 0 ? $" {Suggest.Plural(unseen, "failure")} in the background." : ""));
            return failed + unloaded + unseen == 0 ? 0 : 1;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    /// <summary>
    /// Refuses, after running them, files that only define things and tests: running them tests nothing, and would pass
    /// for tests that had passed. A file that does anything else makes them a program, which may keep tests.
    /// </summary>
    /// <param name="files">Each file that was run, and the name to give it in a command.</param>
    internal static void RefuseTestsAlone(
        Evaluator evaluator, IReadOnlyList<(string File, string Named)> files, string program)
    {
        (SourcePosition At, string Named) first = default;
        foreach (var (file, named) in files)
        {
            var text = File.ReadAllText(file);
            foreach (var form in Evaluator.ParseFile(file, text, SourcePosition.Intern(file, text)))
            {
                if (form is not List { IsEmpty: false } list) continue;
                var head = Evaluator.Unprefixed((list.First as Symbol)?.ToSyntax() ?? "");
                if (IsDeftest(head))
                {
                    if (!first.At.IsKnown) first = (list.Position, named);
                }
                else if (head is not ("require" or "import" or "module" or "load") && !head.StartsWith("def", StringComparison.Ordinal))
                    return;
            }
        }

        if (!first.At.IsKnown || Registered(evaluator).Count == 0) return;
        var written = first.Named!.Contains(' ') ? $"\"{first.Named}\"" : first.Named;
        var message = $"run: nothing was tested: {first.Named} has tests, which {program} test runs";
        throw new EvalException(message, first.At)
        {
            Explain = _ => new Diagnostic("Tests not run")
            {
                Primary = new Label(default, "this test was not run"),
                Text = message,
                Hint = $"Run {program} test {written}."
            }
        };
    }

    /// <summary>
    /// Whether a file has a deftest among its code. One that does not read might, and lispish check says what is wrong.
    /// </summary>
    internal static bool HasTest(string file)
    {
        static bool Within(SExprBase code) => code is List { IsEmpty: false } list
            && (list.First as Symbol)?.ToSyntax() is var head && head != "quote"
            && (head is not null && IsDeftest(head) || list.Any(Within));

        var text = File.ReadAllText(file);
        try
        {
            return Evaluator.ParseFile(file, text, SourcePosition.Intern(file, text)).Any(Within);
        }
        catch (ParseException)
        {
            return true;
        }
    }

    /// <summary>Whether a form that starts with this makes a test, under whatever alias its module has.</summary>
    private static bool IsDeftest(string head) =>
        head == "deftest" || head.EndsWith("/deftest", StringComparison.Ordinal);

    private static Exception Known(Exception e) => e is EvalException or ParseException or IOException or UnauthorizedAccessException
        ? e
        : Evaluator.Unexpected(e, null, default);

    private static List<(string, SExprBase)> Registered(Evaluator evaluator)
    {
        evaluator.Eval(Parser.Parse("(require lispish.testing :as %testing)"));
        return [.. Sequences.Items(evaluator.Eval(Parser.Parse("(%testing/registered-tests)"))).Select(test =>
        {
            var parts = Sequences.Items(test).ToArray();
            return (((StringValue)parts[0]).Value, parts[1]);
        })];
    }

    private static IReadOnlyList<string> Tests(string folder, string beside)
    {
        var tests = Path.Combine(folder, Folder);
        IReadOnlyList<string> found = Directory.Exists(tests) ? Check.Sources(tests) : [];
        return found.Count > 0
            ? found
            : throw EvalException.CommandLine($"test: there are no tests: no .lsp file in {Folder}/", "No tests",
                $"Put test files in a folder named {Folder}, beside {beside}.");
    }

    private static string Summary(int passed, int failed, int unloaded)
    {
        var tests = passed + failed;
        var summary = failed == 0 && unloaded == 0
            ? $"{Suggest.Plural(tests, "test")} passed."
            : $"{Suggest.Plural(tests, "test")}: {passed} passed" + (failed > 0 ? $", {failed} failed." : ".");
        return unloaded == 0 ? summary : $"{summary} {Suggest.Plural(unloaded, "file")} could not be loaded.";
    }

    // The files to run, the folder they are named from, and what gives each evaluator the packages. A file that is in a
    // project or a library is run as part of it.
    private static (string Folder, IReadOnlyList<string> Files, Action<Evaluator>? Give) Files(string path)
    {
        if (Project.Find(path) is { } file)
        {
            var project = Project.Open(file);
            return (project.Folder, Tests(project.Folder, Project.FileName), project.GivePackagesTo);
        }

        var full = Path.GetFullPath(path);
        if (File.Exists(full))
        {
            if (Project.FindAbove(Path.GetDirectoryName(full)!) is { } owner)
            {
                var around = Project.Open(owner);
                return (around.Folder, [full], around.GivePackagesTo);
            }

            var beside = Path.GetDirectoryName(full)!;
            return Library.Above(beside, "test") is { } above
                ? (above.Folder, [full], above.Open("test").Give)
                : (beside, [full], null);
        }

        if (Library.Find(full, "test") is { } library)
        {
            var tests = Tests(library.Folder, "the .csproj");
            return (library.Folder, tests, library.Open("test").Give);
        }

        throw Directory.Exists(full)
            ? EvalException.CommandLine($"test: there is no {Project.FileName} in {path}", "No project",
                "Name a test file, or the folder of a project.")
            : EvalException.CommandLine($"test: there is no file or folder {path}", "Nothing to test",
                "Name a test file, or the folder of a project.");
    }
}
