namespace Lispish;

/// <summary>The options of the command line that do something of their own, instead of running a file.</summary>
public static class CommandLine
{
    private const string Usage = """
        usage: lispish                                     run the project here, or start the REPL if there is none
               lispish [--errors=json|text] file.lsp [argument ...]
                                                           run a file, with the arguments as *args*
               lispish [--errors=json|text] folder|project.lsp [argument ...]
                                                           run the project that the folder's project.lsp describes
               lispish repl                                start the REPL
               lispish fmt [--width columns] [--check] [file or folder ...]
                                                           format files, or standard input
        """;

    /// <summary>
    /// The program to run and its arguments, or null for the REPL: that is <c>lispish repl</c>, or no arguments in a
    /// folder with no project.lsp.
    /// </summary>
    /// <param name="folder">The current folder.</param>
    internal static string[]? Program(string[] args, string folder) => args switch
    {
        ["repl"] => null,
        [] => Project.Find(folder) is { } project ? [project] : null,
        _ => args
    };

    /// <summary>
    /// What to exit with, for --help, --version, an option there is none of or a command used wrongly; null if the arguments are for running.
    /// </summary>
    public static int? Options(IReadOnlyList<string> args, TextWriter output, TextWriter errors)
    {
        if (args is ["repl", _, ..])
        {
            errors.WriteLine("lispish: repl takes no arguments");
            errors.WriteLine(Usage);
            return 2;
        }

        if (args.Count == 0 || !args[0].StartsWith('-')
            || args[0].StartsWith("--errors", StringComparison.Ordinal))
            return null;

        switch (args[0])
        {
            case "--help" or "-h":
                output.WriteLine(Usage);
                return 0;
            case "--version":
                output.WriteLine($"lispish {LispishVersion.Current}");
                return 0;
            default:
                errors.WriteLine($"lispish: there is no {args[0]} option");
                errors.WriteLine(Usage);
                return 2;
        }
    }
}
