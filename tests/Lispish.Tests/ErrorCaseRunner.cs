using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;

namespace Lispish.Tests;

/// <summary>
/// A program in ErrorCases that goes wrong: one file, or a folder with a main.lsp or a project.lsp. The folder of a name
/// that starts with restore- is given to lispish restore, with --locked if the name says locked, rather than run. A name
/// with no-sdk in it is run as where there is no .NET SDK. A folder whose name starts with cli-check- is
/// given to lispish check, and of cli-test- to lispish test, cli-pack- to lispish pack (cli-upgrade- to lispish upgrade, with --to 9.0 or next where the name says
/// to-later or to-word, cli-publish- to lispish publish, writing out unless the name says
/// to-project, to-file, to-inside-file or to-mine, and cli-new- to lispish new, with the words that its main.lsp has in a comment, as cli-doc- is to lispish doc): one with one-file in its name is asked for its main.lsp, one with no-path in its name is asked for a file that is not there, and one with no-files a
/// folder that holds nothing. The main.lsp of a name that starts with cli-line- is a command line in a comment, which is
/// read as the programs read theirs, and what is said of it is shown. A name that starts with native- is run with the forms
/// of Lispish.Extension.Tests. A case folder's other files, such as a lock file, are there
/// too, with $framework in them for the .NET that is running, which the output calls net11.0.
/// </summary>
public sealed record ErrorCase(string Name)
{
    // Lispish.Duck.Tests compiles this file too, and keeps cases of its own.
    public static string Folder { get; set; } = Path.Combine(Path.GetDirectoryName(Here())!, "ErrorCases");

    private static string Here([CallerFilePath] string here = "") => here;

    public bool IsFolder => Directory.Exists(Path.Combine(Folder, Name));
    public string Expected => Path.Combine(Folder, Name + ".txt");

    /// <summary>Its files, the one that is run first: a project.lsp where there is one, else main.lsp.</summary>
    public IReadOnlyList<string> Files => IsFolder
        ? [.. Directory.GetFiles(Path.Combine(Folder, Name), "*.lsp")
            .OrderBy(f => Path.GetFileName(f) switch { "project.lsp" => 0, "main.lsp" => 1, _ => 2 })]
        : [Path.Combine(Folder, Name + ".lsp")];

    public static IReadOnlyList<ErrorCase> All() =>
    [
        .. Directory.GetFiles(Folder, "*.lsp").Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Concat(Directory.GetDirectories(Folder).Select(d => Path.GetFileName(d)!))
            .Order(StringComparer.Ordinal).Select(n => new ErrorCase(n))
    ];
}

/// <summary>A place an error was raised from: a line of C#, or what a raise-error or throw in a library holds.</summary>
public sealed record Hit(string Message, string File, int Line, int Column);

/// <summary>What running a case showed the user, and where that was raised from.</summary>
public sealed record CaseResult(
    string Source, string Output, IReadOnlyList<string> Files, IReadOnlyList<Violation> Violations,
    IReadOnlyList<Hit> Hits, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
/// Runs a case as <c>lispish case.lsp</c> does, once per test run. Tests that use it must not run in parallel with
/// others: it listens to every exception thrown in the process.
/// </summary>
public static partial class ErrorCaseRunner
{
    public static bool Recording => Mode is "record" or "accept";
    public static string? Mode => System.Environment.GetEnvironmentVariable("LISPISH_ERRORS");

    private static readonly ConcurrentDictionary<string, Lazy<CaseResult>> Results = new();

    public static CaseResult Run(ErrorCase @case) =>
        Results.GetOrAdd(@case.Name, _ => new Lazy<CaseResult>(() => Fresh(@case, null))).Value;

    /// <summary>Runs a case again with some of its files changed, as a fix would change them.</summary>
    public static CaseResult Run(ErrorCase @case, IReadOnlyDictionary<string, string> changed) => Fresh(@case, changed);

    /// <summary>
    /// Held by whatever reads or writes files by relative path, or changes the current folder, which is the whole
    /// process's. DisableParallelization does not keep such test classes apart.
    /// </summary>
    public static readonly SemaphoreSlim CurrentFolder = new(1, 1);

    /// <summary>The version of Lispish that the cases are run as.</summary>
    private const string Version = "0.1.0";

    public const string Unfinished = "(the program did not finish)";

    private static CaseResult Fresh(ErrorCase @case, IReadOnlyDictionary<string, string>? changed)
    {
        CurrentFolder.Wait();
        // A release changes the version, which must not change what a case shows, or whether it goes wrong at all.
        LispishVersion.Pretend(Version);
        try
        {
            return InFolder(@case, changed);
        }
        finally
        {
            LispishVersion.Pretend(null);
            CurrentFolder.Release();
        }
    }

    private static CaseResult InFolder(ErrorCase @case, IReadOnlyDictionary<string, string>? changed)
    {
        var folder = Directory.CreateTempSubdirectory("lispish-case-").FullName;
        var thrown = new ConcurrentQueue<Exception>();
        var hits = new ConcurrentQueue<Hit>();
        var inHandler = new ThreadLocal<bool>();
        Assembly[] library = [typeof(Evaluator).Assembly, typeof(SExprBase).Assembly];

        void FirstChance(object? sender, FirstChanceExceptionEventArgs e)
        {
            if (inHandler.Value) return;
            inHandler.Value = true;
            try
            {
                thrown.Enqueue(e.Exception);
                var frames = new StackTrace(fNeedFileInfo: true).GetFrames();
                var frame = frames.FirstOrDefault(f => f.GetMethod()?.DeclaringType?.Assembly is { } from && library.Contains(from));
                if (frame?.GetFileName() is { } file)
                    hits.Enqueue(new Hit(MessageOf(e.Exception), file.Replace('\\', '/'), frame.GetFileLineNumber(), 0));
            }
            finally
            {
                inHandler.Value = false;
            }
        }

        // The packages of the case, which the process is not to keep for the cases after it.
        string[] libraries = [];
        try
        {
            var names = @case.Files.Select(f => Path.GetFileName(f)!).ToList();
            foreach (var file in @case.Files) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
            if (@case.IsFolder) CopyOthers(Path.Combine(ErrorCase.Folder, @case.Name), folder);
            libraries = RestoreLibraries(folder);
            foreach (var (name, text) in changed ?? new Dictionary<string, string>())
                File.WriteAllText(Path.Combine(folder, name), text);
            var source = string.Join('\n', names.Select(n => File.ReadAllText(Path.Combine(folder, n))));
            // A case that may run dotnet is given no package source, so that nothing waits on a network, and as long as
            // dotnet may take on a busy machine.
            var restores = @case.Name.StartsWith("restore-", StringComparison.Ordinal) || Restoring().IsMatch(source);
            if (restores)
                File.WriteAllText(Path.Combine(folder, "nuget.config"),
                    "<configuration><packageSources><clear /></packageSources></configuration>");

            var shown = new StringWriter();
            var background = new ConcurrentQueue<Exception>();
            void Say(string text)
            {
                lock (shown) shown.WriteLine(text);
            }

            string Output()
            {
                string text;
                lock (shown) text = shown.ToString();
                text = text.ReplaceLineEndings("\n").TrimEnd('\n')
                    .Replace("/private" + folder + Path.DirectorySeparatorChar, "")
                    .Replace(folder + Path.DirectorySeparatorChar, "")
                    .Replace(folder, ".");
                // A hint names net10.0 whichever .NET is running, so it is left as it is.
                text = Regex.Replace(text, $"(?<!Target ){Regex.Escape(Packages.Framework)}", "net11.0");
                // How deep the stack goes depends on the machine that runs it.
            text = Times().Replace(Depth().Replace(text, "after N nested calls"), "(N times)");
            return Redefined().Replace(Pid().Replace(text, "#<pid N>"), "$1");
            }

            Exception? escaped = null;
            // An optimized build can reach the call limit before the stack is full, which recur-depth is there to show.
            using var evaluator = new Evaluator
            {
                MaxCallDepth = @case.Name == "recur-depth" ? int.MaxValue : 10_000
            };
            // The forms that an extension has given, written with the public surface alone.
            if (@case.Name.StartsWith("native-", StringComparison.Ordinal)) NativeFormsOf(evaluator);
            if (@case.Name.StartsWith("extension-", StringComparison.Ordinal)) ExtensionsOf(evaluator);
            if (@case.Name.StartsWith("web-hook-", StringComparison.Ordinal)) WebFormsOf(evaluator);
            // A function that a host has given, which throws what .NET might.
            evaluator.Define("host-fails", _ => throw new InvalidOperationException("the number is taken"));
            // As the defaults write them to standard error.
            evaluator.ProcessCrashed = (pid, error) =>
            {
                background.Enqueue(error);
                Say($"Process {pid.ToSyntax()} crashed:\n{DiagnosticRenderer.Render(error)}");
            };
            evaluator.UnhandledAsyncError = error =>
            {
                background.Enqueue(error);
                Say($"Unhandled error in an async function:\n{DiagnosticRenderer.Render(error)}");
            };
            evaluator.UnseenFailed = Say;
            evaluator.TellingOfTask = (error, said) => background.Enqueue(new Told(error, said));
            evaluator.SharingWarning = message => Say("Warning: " + message);
            evaluator.DeprecationWarning = message => Say("Warning: " + message);
            evaluator.Raising = (form, error) =>
            {
                foreach (var part in form.Prepend(form))
                    if (part.Position.SourceId is { } id && EmbeddedSources.IsEmbedded(id))
                        hits.Enqueue(new Hit(
                            MessageOf(error), RaiseSites.FileOf(id), part.Position.Line, part.Position.Column));
            };

            AppDomain.CurrentDomain.FirstChanceException += FirstChance;
            try
            {
                Packages.TestHost.Value = @case.Name.Contains("no-sdk") ? Path.Combine(folder, "no-dotnet") : null;
                var run = Task.Factory.StartNew(
                    Command(@case.Name, folder, Path.Combine(folder, names[0]), new Writer(Say), evaluator),
                    TaskCreationOptions.LongRunning);
                if (!run.Wait(TimeSpan.FromSeconds(restores ? 300 : 120))) Say(Unfinished);
            }
            catch (AggregateException e)
            {
                escaped = e.InnerException;
            }

            // An error in a process or a go block may arrive after the program has ended.
            var expected = changed is null && File.Exists(@case.Expected)
                ? File.ReadAllText(@case.Expected).ReplaceLineEndings("\n").TrimEnd('\n')
                : null;
            if (Concurrent().IsMatch(source))
            {
                // Recording waits for what was shown last time too, as a busy machine may be slow to show it, and
                // then for a while more, as there may now be more to show.
                if (expected is not null) SpinWait.SpinUntil(() => Output() == expected, TimeSpan.FromSeconds(3));
                if (Recording || expected is null) Thread.Sleep(500);
            }

            AppDomain.CurrentDomain.FirstChanceException -= FirstChance;
            var output = Output();

            // Which of the exceptions thrown are the ones that were shown.
            var reported = background.ToList();
            var written = shown.ToString().ReplaceLineEndings("\n");
            var last = thrown.Reverse().FirstOrDefault(e =>
                e is EvalException or ParseException or IOException or UnauthorizedAccessException
                && written.Contains(DiagnosticRenderer.Render(e)));
            if (last is not null) reported.Add(last);

            var messages = reported.SelectMany(Chain).Select(MessageOf).ToList();
            var nextStep = reported.Count > 0 && reported.All(e => DiagnosticOf(e)
                is { Hint: not null } or { Expected: not null } or { Fixes.Count: > 0 });
            // What check alone finds is never thrown, so it is asked for again as an editor has it.
            if (reported.Count == 0 && @case.Name.StartsWith("cli-check-", StringComparison.Ordinal))
            {
                var server = LanguageServer.Server.ForCheck(() => new Evaluator());
                var main = Path.Combine(folder, "main.lsp");
                // What is required is only found from a file.
                if (File.Exists(main)) server.Reach(main);
                var errors = (File.Exists(main) ? server.Check(main).Findings : server.CheckText("file:///main.lsp", source))
                    .Where(f => f.Severity == 1).ToList();
                nextStep = errors.Count > 0 && errors.All(f => f.Whole is { Hint: not null });
            }

            return new CaseResult(
                source, output, names,
                ErrorCriteria.Check(source, output, names, nextStep, escaped is null ? null : $"{escaped.GetType().Name}: {escaped.Message}"),
                [.. hits.Where(h => h.Message.Length > 0 && messages.Any(m => m.Contains(h.Message)))],
                [.. reported.Select(DiagnosticOf).OfType<Diagnostic>()]);
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= FirstChance;
            Packages.TestHost.Value = null;
            Packages.TestCache.Value = null;
            Packages.TestPack.Value = null;
            foreach (var id in libraries) Packages.Forget(id);
            Directory.Delete(folder, recursive: true);
        }
    }

    // Lispish.Duck.Tests compiles this file too, and has no native forms.
    static partial void NativeFormsOf(Evaluator evaluator);
    static partial void ExtensionsOf(Evaluator evaluator);
    static partial void WebFormsOf(Evaluator evaluator);

    // What a case is run with, by its name. It is chosen here rather than in what is run, so that a program has the
    // same stack to run in whatever commands there are: how deep one gets before it runs out decides what it says.
    private static Func<int> Command(string name, string folder, string main, TextWriter said, Evaluator evaluator)
    {
        if (name.StartsWith("restore-", StringComparison.Ordinal))
            return () => Restore.Run(folder, name.Contains("locked"), said, said);
        if (name.StartsWith("cli-check-", StringComparison.Ordinal))
            return () => Check.Run(Asked(name, folder), said, said);
        if (name.StartsWith("cli-test-", StringComparison.Ordinal))
            return () => Testing.Run(Asked(name, folder), said, said);
        if (name.StartsWith("cli-pack-", StringComparison.Ordinal))
            return () => Pack.Run(folder, null, said, said);
        if (name.StartsWith("cli-new-", StringComparison.Ordinal))
            return () =>
            {
                var words = Words(File.ReadAllText(main));
                return New.Run(words[0], Path.Combine(folder, string.Join(' ', words[1..])), said, said);
            };
        if (name.StartsWith("cli-doc-", StringComparison.Ordinal))
            return () => Documentation.Run(Words(File.ReadAllText(main)), false, said, said);
        if (name.StartsWith("cli-publish-", StringComparison.Ordinal))
            return () => Publish.Run(folder,
                name.Contains("to-project") ? folder
                : name.Contains("to-inside-file") ? Path.Combine(folder, "project.lsp", "out")
                : Path.Combine(folder, name.Contains("to-file") ? "project.lsp" : name.Contains("to-mine") ? "mine" : "out"),
                said, said);
        if (name.StartsWith("cli-line-", StringComparison.Ordinal))
            return () => ReadCommandLine(File.ReadAllText(main), folder, said);
        if (!name.StartsWith("cli-upgrade-", StringComparison.Ordinal))
            return () => Script.Run(main, [], said, evaluator);
        var to = name.Contains("to-later") ? "9.0" : name.Contains("to-word") ? "next" : null;
        return () => Upgrade.Run(folder, to, said, said);
    }

    // The path that the command of a case is given.
    // What is said of a command line, written as ; lispish check --fast.
    private static int ReadCommandLine(string written, string folder, TextWriter said)
    {
        var words = Words(written);
        var tool = words[0] == "lispish-web" ? Tool.LispishWeb : Tool.Lispish;
        if (CommandLine.Read(tool, words[1..], folder) is not Command.Say told) return 0;
        said.WriteLine(told.Text);
        return told.Status;
    }

    private static string[] Words(string written) =>
        written.TrimStart(';').Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Asked(string name, string folder) =>
        name.Contains("one-file") ? Path.Combine(folder, "main.lsp")
        : name.Contains("no-path") ? Path.Combine(folder, "missing.lsp")
        : name.Contains("no-files") ? Directory.CreateDirectory(Path.Combine(folder, "empty")).FullName
        : folder;

    // A case with a folder of .libraries has a restored project, whose packages are made from what is in it: a folder for
    // each package, with its .lsp files, and needs.txt, extension.txt and lispish.txt for what else it has.
    private static string[] RestoreLibraries(string folder)
    {
        var sources = Path.Combine(folder, ".libraries");
        if (!Directory.Exists(sources)) return [];
        var libraries = Directory.GetDirectories(sources).Order(StringComparer.Ordinal).Select(source =>
        {
            string[] Lines(string name) => File.Exists(Path.Combine(source, name))
                ? File.ReadAllLines(Path.Combine(source, name))
                : [];
            var files = Directory.GetFiles(source, "*.lsp", SearchOption.AllDirectories).ToDictionary(
                // A name that a disk cannot have is written so.
                file => Path.GetRelativePath(source, file).Replace('\\', '/').Replace("__up__", ".."),
                File.ReadAllText);
            return new TestLibrary(Path.GetFileName(source), files)
            {
                Needs = Lines("needs.txt"),
                Extensions =
                [
                    .. Lines("extension.txt")
                        .Select(name => typeof(TestLibrary).Assembly.GetType($"Lispish.Tests.{name}", true)!)
                ],
                Lispish = Lines("lispish.txt").FirstOrDefault()
            };
        }).ToArray();
        // Without a project.lsp the folder is the library's own, and what is in .libraries is what it packs to.
        if (!File.Exists(Path.Combine(folder, Project.FileName)))
        {
            var library = libraries.Single();
            // With a cache of its own.
            Packages.TestCache.Value = Path.Combine(folder, "cache");
            var empty = File.Exists(Path.Combine(sources, library.Id, "no-assembly.txt"));
            // As many as the case says dotnet pack makes, of which there is mostly one.
            var counted = Path.Combine(sources, library.Id, "packages.txt");
            var count = File.Exists(counted) ? int.Parse(File.ReadAllText(counted)) : 1;
            Packages.TestPack.Value = (_, into) =>
            {
                for (var i = 0; i < count; i++)
                    LibraryFixture.Packed(into, library with { Version = $"1.0.{i}" }, empty);
            };
            return [library.Id];
        }

        LibraryFixture.Restored(
            folder, Project.Read(Path.Combine(folder, Project.FileName), needsMain: false).Listed, libraries);
        return [.. libraries.Select(l => l.Id)];
    }

    private static void CopyOthers(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            // The .lsp files at the top are the case's own, which are copied, and changed by fixes, as such.
            if (file.EndsWith(".lsp", StringComparison.Ordinal) && Path.GetDirectoryName(file) == from) continue;
            var copy = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.WriteAllText(copy, File.ReadAllText(file).Replace("$framework", Packages.Framework));
            // What is beside the note of a restored folder, which is looked for and, in these cases, never loaded.
            if (Path.GetFileName(file) == "restored.json")
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(copy)!, Packages.MainAssembly), "");
        }
    }

    private static IEnumerable<Exception> Chain(Exception? e)
    {
        for (; e is not null; e = e.InnerException) yield return e;
    }

    private static string MessageOf(Exception e) => e is EvalException own ? own.Detail : e.Message;

    // What was said of a task that failed with nothing looking at it.
    private sealed class Told(Exception cause, Diagnostic said) : Exception(cause.Message, cause)
    {
        public Diagnostic Said { get; } = said;
    }

    private static Diagnostic? DiagnosticOf(Exception e) => e switch
    {
        Told x => x.Said,
        EvalException x => x.Diagnostic,
        ParseException x => x.Diagnostic,
        _ => null
    };

    private sealed class Writer(Action<string> line) : StringWriter
    {
        public override void WriteLine(string? value) => line(value ?? "");
    }

    // A type that is made again in the same process is numbered.
    [GeneratedRegex(@"(LispishDefined\.\w+?)_v\d+")] private static partial Regex Redefined();
    [GeneratedRegex(@"\(package\b|:packages")] private static partial Regex Restoring();
    [GeneratedRegex(@"#<pid \d+>")] private static partial Regex Pid();
    [GeneratedRegex(@"after \d+ nested calls")] private static partial Regex Depth();
    [GeneratedRegex(@"\(\d{3,} times\)")] private static partial Regex Times();
    [GeneratedRegex(@"spawn|\(go\b|go-loop|async|flow/|thread|\bserver\b|\(agent\b")] private static partial Regex Concurrent();
}
