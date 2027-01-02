namespace Lispish;

/// <summary>The two programs, which read their command lines almost alike.</summary>
public enum Tool { Lispish, LispishWeb }

/// <summary>What a command line asks for.</summary>
internal abstract record Command
{
    private Command() { }

    public sealed record Repl : Command;

    /// <summary>A file, or the project of a folder or a project.lsp, to run with the arguments.</summary>
    public sealed record Run(string Path, string[] Arguments, bool Json = false) : Command;

    /// <summary>Files to run one after another, as lispish-web does.</summary>
    public sealed record RunFiles(string[] Paths) : Command;

    /// <summary>The project of a folder or a project.lsp, to restore the packages of.</summary>
    public sealed record Restore(string Path, bool Locked) : Command;

    /// <summary>A project or a file to report the problems of, without running it.</summary>
    public sealed record Check(string Path, bool Json = false) : Command;

    /// <summary>A project or a file to run the tests of.</summary>
    public sealed record Test(string Path) : Command;

    /// <summary>A project to move to another version of Lispish, the one that is running if none is given.</summary>
    public sealed record Upgrade(string Path, string? To) : Command;

    /// <summary>A project to make, of a kind, in a folder of the name.</summary>
    public sealed record New(string Kind, string Path) : Command;

    /// <summary>A project to copy into a folder that runs, bin/publish inside it if none is given.</summary>
    public sealed record Publish(string Path, string? To) : Command;

    /// <summary>A library to make the package of, into bin/pack inside it if no folder is given.</summary>
    public sealed record Pack(string Path, string? To) : Command;

    /// <summary>The documentation of a name or a page, or a search of it.</summary>
    public sealed record Doc(string[] Words, bool Search) : Command;

    public sealed record Format(string[] Arguments) : Command;

    /// <summary>The language server, on standard input and output.</summary>
    public sealed record Lsp : Command;

    /// <summary>The debug adapter, on standard input and output.</summary>
    public sealed record Dap : Command;

    /// <summary>Something to say instead of running anything: to standard error if the status is not 0.</summary>
    public sealed record Say(string Text, int Status) : Command;
}

/// <summary>Reads the command line of lispish and of lispish-web.</summary>
internal static class CommandLine
{
    private const string Usage = """
        usage: lispish                                     run the project here, or start the REPL if there is none
               lispish [--errors=json|text] file.lsp [argument ...]
                                                           run a file, with the arguments as *args*
               lispish [--errors=json|text] folder|project.lsp [argument ...]
                                                           run the project that the folder's project.lsp describes
               lispish repl                                start the REPL
               lispish new console|web name                make a new project in a folder of that name
               lispish new library|extension name          make a library: Lispish alone, or with C#
               lispish restore [--locked] [folder|project.lsp]
                                                           restore a project's packages, to run it with no .NET SDK
               lispish upgrade [--to version] [folder|project.lsp]
                                                           move a project or a library to this version
               lispish publish [-o folder] [folder|project.lsp]
                                                           make a folder that runs with no .NET SDK
               lispish pack [-o folder] [folder]           check and test a library, and make its .nupkg
               lispish check [folder|project.lsp|file.lsp] report problems without running the program
               lispish test [folder|project.lsp|file.lsp]  run a project's or a library's tests, or a file's
               lispish doc [name | page.md | --search words]
                                                           read the documentation, with no network
               lispish [--errors=json|text] check [folder|project.lsp|file.lsp]
                                                           report problems as JSON, for a program to read
               lispish fmt [--width columns] [--check] [file or folder ...]
                                                           format files, or standard input
               lispish lsp                                 start the language server, which an editor runs
               lispish dap                                 start the debug adapter, which an editor runs
               lispish help [command]                      show this, or what one command takes
        """;

    private const string WebUsage = """
        usage: lispish-web                                 run the project here, or start the REPL if there is none
               lispish-web file.lsp ...                    run files one after another, with the web forms
               lispish-web folder|project.lsp [argument ...]
                                                           run the project that the folder's project.lsp describes
               lispish-web publish [-o folder] [folder|project.lsp]
                                                           make a folder that runs with no .NET SDK
               lispish-web check [folder|project.lsp|file.lsp]
                                                           report problems without running the program
               lispish-web test [folder|project.lsp|file.lsp]
                                                           run tests, with the web forms
               lispish-web doc [name | page.md | --search words]
                                                           read the documentation, with no network
               lispish-web repl                            start the REPL
               lispish-web help [command]                  show this, or what one command takes
        """;

    /// <param name="folder">The current folder.</param>
    public static Command Read(Tool tool, string[] args, string folder)
    {
        var web = tool == Tool.LispishWeb;
        string[] onlyLispish = ["new", "restore", "upgrade", "pack", "fmt", "lsp", "dap"];
        var (name, usage) = web ? ("lispish-web", WebUsage) : ("lispish", Usage);
        Command Wrong(string reason) => new Command.Say($"{name}: {reason}\n{usage}", 2);
        const string ErrorsUse = "--errors is json or text, and comes before check, or a file or project to run";

        var json = false;
        if (!web && args is [var option, ..] && option.StartsWith("--errors", StringComparison.Ordinal))
        {
            var (format, rest) = Script.ErrorsOption(args);
            if (format is null) return Wrong(ErrorsUse);
            (json, args) = (format.Value, rest);
        }

        Command Restore(string[] given)
        {
            if (given.FirstOrDefault(a => a.StartsWith('-') && a != "--locked") is { } unknown)
                return Wrong($"restore has no {unknown} option");
            string[] paths = [.. given.Where(a => a != "--locked")];
            return paths.Length > 1
                ? Wrong("restore takes one folder or project.lsp")
                : new Command.Restore(paths is [var path] ? path : ".", given.Contains("--locked"));
        }

        Command Upgrade(string[] given)
        {
            return TakeValue("--to", given, out var to, out var rest)
                ? OnePath("upgrade", rest, path => new Command.Upgrade(path, to))
                : Wrong("--to takes a version, as in --to 0.2");
        }

        Command New(string[] given)
        {
            if (given.FirstOrDefault(a => a.StartsWith('-')) is { } unknown) return Wrong($"new has no {unknown} option");
            return given is [var kind, var path]
                ? new Command.New(kind, path)
                : Wrong("new takes a kind of project and a name, as in lispish new console hello");
        }

        Command Publish(string[] given)
        {
            return TakeValue("-o", given, out var to, out var rest)
                ? OnePath("publish", rest, path => new Command.Publish(path, to))
                : Wrong("-o takes a folder, as in -o out");
        }

        Command Pack(string[] given)
        {
            return TakeValue("-o", given, out var to, out var rest)
                ? OnePath("pack", rest, path => new Command.Pack(path, to))
                : Wrong("-o takes a folder, as in -o out");
        }

        // An option that is followed by its value, taken out of the rest. False if the value is missing.
        static bool TakeValue(string option, string[] given, out string? value, out string[] rest)
        {
            (value, rest) = (null, given);
            var at = Array.IndexOf(given, option);
            if (at < 0) return true;
            if (at + 1 >= given.Length) return false;
            (value, rest) = (given[at + 1], [.. given[..at], .. given[(at + 2)..]]);
            return true;
        }

        Command Doc(string[] given)
        {
            var search = given is ["--search", ..];
            var words = search ? given[1..] : given;
            if (search && words.Length == 0) return Wrong("--search takes the words to look for");
            if (!search && words is [var first, ..] && first.StartsWith("--", StringComparison.Ordinal))
                return Wrong($"doc has no {first} option");
            return !search && words.Length > 1
                ? Wrong("doc takes one name or page, or --search and words")
                : new Command.Doc(words, search);
        }

        // The one path a command is for, which is the current folder if none is given.
        Command OnePath(string command, string[] given, Func<string, Command> made)
        {
            if (given.FirstOrDefault(a => a.StartsWith('-')) is { } unknown)
                return Wrong($"{command} has no {unknown} option");
            return given.Length > 1
                ? Wrong($"{command} takes one folder or file")
                : made(given is [var path] ? path : ".");
        }

        string[] commands = web
            ? ["publish", "check", "test", "doc", "repl", "help"]
            : ["new", "restore", "upgrade", "publish", "pack", "check", "test", "doc", "fmt", "lsp", "dap", "repl", "help"];

        // The lines of the usage that are about one command.
        Command HelpFor(string command)
        {
            // What lispish-web says of a command that only lispish has, when it is run.
            if (web && onlyLispish.Contains(command)) return OnlyLispish(command);
            if (!commands.Contains(command)) return Wrong($"there is no {command} command");
            var lines = usage.ReplaceLineEndings("\n").Split('\n');
            var said = new List<string>();
            var about = false;
            foreach (var line in lines)
            {
                var text = line.StartsWith("usage: ", StringComparison.Ordinal) ? line[7..] : line.TrimStart();
                if (text.StartsWith(name + " ", StringComparison.Ordinal))
                    about = text[(name.Length + 1)..].Split(' ') is [var word, ..] && word == command;
                if (about) said.Add(line);
            }

            said[0] = "usage: " + said[0].TrimStart();
            return new Command.Say(string.Join('\n', said), 0);
        }

        // Whether a word names nothing: it is not written as a file, and there is none of that name.
        bool Nothing(string word) =>
            word.IndexOfAny(['.', '/', '\\']) < 0 && !Path.Exists(Path.Combine(folder, word));

        Command Unknown(string word)
        {
            var near = Suggest.DidYouMean(Suggest.Similar(word, commands));
            var message = $"there is no {word} command, and no file or folder of that name";
            // What reads errors as json was most likely running a file, and is answered in kind.
            return json
                ? new Command.Say(DiagnosticJson.Render(EvalException.CommandLine(message, "Unknown command",
                    near ?? $"Run {name} help for the commands.")), 2)
                : Wrong(message + (near is null ? "" : $". {near}"));
        }

        Command OnlyLispish(string command) => command is "fmt" or "lsp" or "dap"
            ? Wrong($"{command} is a command of lispish: run lispish {command}")
            : Wrong($"{command} is a command of lispish, which is run where the .NET SDK is");

        if (args is [var asked, .. var after] && commands.Contains(asked) && asked != "help"
            && after.Any(a => a is "--help" or "-h"))
            return HelpFor(asked);

        Command command = args switch
        {
            ["help"] => new Command.Say(usage, 0),
            ["help", var about] => HelpFor(about),
            ["help", ..] => Wrong("help takes one command"),
            [var word, ..] when web && onlyLispish.Contains(word) => OnlyLispish(word),
            ["upgrade", .. var given] => Upgrade(given),
            ["check", .. var given] => OnePath("check", given, path => new Command.Check(path)),
            ["test", .. var given] => OnePath("test", given, path => new Command.Test(path)),
            ["doc", .. var given] => Doc(given),
            ["fmt", .. var given] => new Command.Format(given),
            // Some clients name the transport, and standard input and output is the only one.
            ["lsp"] or ["lsp", "--stdio"] => new Command.Lsp(),
            ["dap"] => new Command.Dap(),
            ["lsp" or "dap", ..] => Wrong($"{args[0]} takes no arguments"),
            ["restore", .. var given] => Restore(given),
            ["new", .. var given] => New(given),
            ["publish", .. var given] => Publish(given),
            ["pack", .. var given] => Pack(given),
            ["repl"] => new Command.Repl(),
            ["repl", ..] => Wrong("repl takes no arguments"),
            [] => Project.Find(folder) is { } here ? new Command.Run(here, []) : new Command.Repl(),
            ["--help" or "-h", ..] => new Command.Say(usage, 0),
            ["--version", ..] => new Command.Say($"{name} {LispishVersion.Current}", 0),
            [var first, ..] when first.StartsWith('-') => Wrong($"there is no {first} option"),
            [var first, ..] when Nothing(first) => Unknown(first),
            [var first, .. var rest] when !web || Directory.Exists(first) || Project.Find(first) is not null =>
                new Command.Run(first, rest),
            _ => new Command.RunFiles(args)
        };

        // Only running and checking a program report errors as json.
        return !json ? command : command switch
        {
            Command.Run run => run with { Json = true },
            Command.Check check => check with { Json = true },
            Command.Say => command,
            _ => Wrong(ErrorsUse)
        };
    }
}
