using System.Text.RegularExpressions;

namespace Lispish;

/// <summary>
/// <c>lispish new</c>: the files of a project or a library that runs, checks and passes its tests as it is made. A file that is there
/// is never written over: where one is in the way, nothing at all is made.
/// </summary>
internal static partial class New
{
    public static readonly string[] Kinds = ["console", "web", "library", "extension"];

    /// <summary>Returns the exit code.</summary>
    /// <param name="path">The folder to make it in, the last name of which is its name.</param>
    public static int Run(string kind, string path, TextWriter output, TextWriter errors, bool color = false)
    {
        try
        {
            var name = Name(kind, path);
            var files = IsLibrary(kind) ? LibraryFiles(kind, name) : Files(kind, name);
            RequireFree(path, [.. files.Select(f => f.Name)]);
            foreach (var (file, text) in files)
            {
                var to = Path.Combine(path, file);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(to))!);
                // CreateNew, so that a file made since the check is kept too.
                using var writer = new StreamWriter(new FileStream(to, FileMode.CreateNew));
                writer.Write(text);
            }

            var tool = Tool(kind == "web");
            var (made, then) = IsLibrary(kind) ? ("a library", $"{tool} pack") : ($"a {kind} project", tool);
            output.WriteLine($"""
                Made {made} in {path}. Next:
                  cd {path}
                  {tool} test
                  {then}
                """);
            return 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    private static string Tool(bool web) => web ? "lispish-web" : "lispish";

    // What the project is called.
    private static string Name(string kind, string path)
    {
        if (!Kinds.Contains(kind))
        {
            var near = Suggest.Similar(kind, Kinds);
            throw EvalException.CommandLine($"new: there is no kind of project called {kind}", "Unknown kind of project",
                Suggest.DidYouMean(near) ?? $"The kinds are {string.Join(", ", Kinds[..^1])} and {Kinds[^1]}, as in lispish new web shop.");
        }

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        if (IsLibrary(kind)) return LibraryName(kind, name);
        // As project.lsp reads it, where true, false and nil are not names.
        return ProjectName().IsMatch(name) && Parser.Parse(name) is Symbol
            ? name
            : throw EvalException.CommandLine($"new: {name} cannot be the name of a project", "Not a project name",
                "Start the name with a letter, and use letters, digits, - and _ after it, as in lispish new "
                + $"{kind} my-shop.");
    }

    private static void RequireFree(string path, IReadOnlyList<string> files)
    {
        if (File.Exists(path))
            throw EvalException.CommandLine($"new: {path} is a file", "Files already there",
                "Give a name that no file has.");

        // A file where a folder has to be is in the way too.
        var folders = files.Select(f => Path.GetDirectoryName(f)!).Where(f => f.Length > 0).Distinct();
        string[] taken =
        [
            .. folders.Where(f => File.Exists(Path.Combine(path, f))),
            .. files.Where(f => Path.Exists(Path.Combine(path, f)))
        ];
        if (taken.Length > 0)
            throw EvalException.CommandLine(
                $"new: {path} already has {string.Join(", ", taken)}", "Files already there",
                "Nothing was made. Give a new folder name, or move those files first.");
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_-]*\z")]
    private static partial Regex ProjectName();

    private static (string Name, string Text)[] Files(string kind, string name)
    {
        var web = kind == "web";
        var version = VersionRequirement.ForNewProject(LispishVersion.Current);
        var tool = Tool(web);
        return
        [
            ("project.lsp", $"""
                (project {name}
                  (:lispish "{version}")
                  (:main "src/app.lsp"))

                """),
            ("src/app.lsp", web ? WebApp : ConsoleApp),
            ("src/greeting.lsp", """
                (defn greeting [who]
                  (str "Hello, " who "!"))

                """),
            ("tests/greeting.lsp", """
                (require lispish.testing :refer (deftest is))
                (require "../src/greeting.lsp")

                (deftest "greets by name"
                  (is (= "Hello, Ada!" (greeting "Ada"))))

                """),
            (".gitignore", """
                .lispish/
                bin/
                .env

                """),
            (".dockerignore", string.Join('\n', [.. ProjectFiles.DockerIgnore, Testing.Folder + "/", ""])),
            ("Dockerfile", web ? WebDockerfile(ImageTag(version)) : ConsoleDockerfile(ImageTag(version))),
            ("README.md", Readme(name, tool, web)),
            ("AGENTS.md", Agents(tool))
        ];
    }

    private const string ConsoleApp = """
        (require "greeting.lsp")

        (def who (if (empty? *args*) "world" (first *args*)))
        (System.Console:WriteLine (greeting who))

        """;

    private const string WebApp = """
        (require "greeting.lsp")

        (defendpoints HelloEndpoints
          (get "/hello/{name}" [(name string)] string
            (greeting name)))

        (serve)

        """;

    // The images are for the .NET that made the project, as its lock file is.
    private static string ImageTag(string version) =>
        System.Environment.Version.Major == 10 ? $"{version}-net10.0" : version;

    // Restoring comes before the rest is copied, so that Docker only restores again when those two files change.
    private static string Restored(string tag, string stage = "") => $"""
        FROM ghcr.io/bittercoder/lispish:{tag}{stage}
        COPY project.lsp lispish.lock.jso[n] ./
        RUN lispish restore --locked
        COPY . .
        """;

    private static string ConsoleDockerfile(string tag) => $"""
        {Restored(tag)}
        ENTRYPOINT ["lispish", "."]

        """;

    private static string WebDockerfile(string tag) => $"""
        {Restored(tag, " AS build")}

        FROM ghcr.io/bittercoder/lispish-web:{tag}
        COPY --from=build /app .

        """;

    // What a coding agent needs to be told, as it has seen little Lispish. The rest it can look up.
    private static string Agents(string tool) => $"""
        # Working in Lispish

        Lispish is a Lisp on .NET with Clojure-style syntax. It is not Clojure, and you have probably seen little of it.
        Before you write any, run `{tool} doc agents` and `{tool} doc agent-mistakes`.

        After each change:

        ```sh
        {tool} check    # reports mistakes without running anything
        {tool} test     # runs the tests
        lispish fmt      # formats every file
        ```

        Don't guess a name or how it is called. Look it up with `{tool} doc <name>`, or
        `{tool} doc --search <words>`.

        Strict mode is on, so declare types: `(defn double [(n :type Integer)] :returns Integer (* n 2))`.

        """;

    private static string Readme(string name, string tool, bool web) => $"""
        # {name}

        A Lispish {(web ? "web" : "console")} program.

        ```sh
        {tool}{(web ? "          # serves http://localhost:5000/hello/Ada" : " . Ada    # prints Hello, Ada!")}
        {tool} test     # runs the tests in tests/
        {tool} check    # reports mistakes without running anything
        {tool} publish  # makes bin/publish, which runs with no .NET SDK
        ```

        To run it in a container:

        ```sh
        docker build -t {name.ToLowerInvariant()} .
        docker run --rm {(web ? "-p 8080:8080 " : "")}{name.ToLowerInvariant()}{(web ? "" : " Ada")}
        ```

        If you list packages in `project.lsp`, run `lispish restore` and commit `lispish.lock.json` before you build.

        """;
}
