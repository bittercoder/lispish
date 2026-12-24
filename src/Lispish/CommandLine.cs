namespace Lispish;

/// <summary>The options of the command line that do something of their own, instead of running a file.</summary>
public static class CommandLine
{
    private const string Usage = """
        usage: lispish                                     start the REPL
               lispish [--errors=json|text] file.lsp [argument ...]
                                                           run a file, with the arguments as *args*
               lispish fmt [--width columns] [--check] [file or folder ...]
                                                           format files, or standard input
        """;

    /// <summary>
    /// What to exit with, for --help, --version or an option there is none of; null if the arguments are for running.
    /// </summary>
    public static int? Options(IReadOnlyList<string> args, TextWriter output, TextWriter errors)
    {
        if (args.Count == 0 || !args[0].StartsWith('-')
            || args[0].StartsWith("--errors", StringComparison.Ordinal))
            return null;

        switch (args[0])
        {
            case "--help" or "-h":
                output.WriteLine(Usage);
                return 0;
            case "--version":
                output.WriteLine($"lispish {typeof(CommandLine).Assembly.GetName().Version!.ToString(3)}");
                return 0;
            default:
                errors.WriteLine($"lispish: there is no {args[0]} option");
                errors.WriteLine(Usage);
                return 2;
        }
    }
}
