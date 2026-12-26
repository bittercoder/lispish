namespace Lispish;

/// <summary>
/// <c>lispish pack</c>: makes the .nupkg of a library, once what is in it can be loaded, the library checks with no
/// errors and its tests pass. The tests are run against the package, as an app would have it.
/// </summary>
internal static class Pack
{
    private const string DefaultFolder = "bin/pack";

    /// <summary>Returns the exit code.</summary>
    /// <param name="to">The folder to write the package in, or null for bin/pack in the library's.</param>
    public static int Run(string path, string? to, TextWriter output, TextWriter errors, bool color = false)
    {
        try
        {
            var library = Named(path);
            var built = library.Open("pack");
            RequireHeld(library, built);
            var looked = Check.Look(library.Folder, errors, color, built: built);
            if (looked.Errors > 0)
            {
                errors.WriteLine($"Nothing was packed: check found {Suggest.Plural(looked.Errors, "error")}. "
                                 + "Fix what is shown above, then pack again.");
                return 1;
            }

            if (!Test(library, built, output, errors, color))
            {
                errors.WriteLine("Nothing was packed: the tests did not pass. Fix what is shown above, then pack again.");
                return 1;
            }

            var shown = to ?? Path.Combine(path == "." ? "" : path, DefaultFolder).Replace('\\', '/');
            var folder = Path.GetFullPath(to ?? Path.Combine(library.Folder, DefaultFolder));
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, built.FileName), built.Package);
            output.WriteLine($"Made {Path.Combine(shown, built.FileName).Replace('\\', '/')}. An app uses it once "
                             + "that folder is a source in its nuget.config, or it is pushed to one.");
            return 0;
        }
        catch (Exception e) when (e is EvalException or IOException or UnauthorizedAccessException)
        {
            errors.WriteLine(DiagnosticRenderer.Render(e, color));
            return 1;
        }
    }

    // The library to pack, which may be one whose .csproj says nothing yet of Lispish.
    private static Library Named(string path)
    {
        if (Library.Find(path, "pack") is { } found) return found;
        if (Project.Find(path) is not null)
            throw EvalException.CommandLine($"pack: {Project.FileName} is a program, and not a library", "A program",
                "Run lispish publish to make a folder that runs it.");
        return Library.Only(path)
               ?? throw EvalException.CommandLine($"pack: there is no library in {path}", "No library",
                   "Run lispish pack in the folder that holds the library's .csproj, or name that folder. "
                   + "lispish new library makes one.");
    }

    // A module that is in the folder and not in the package passes its tests here, and is missing for whoever uses it.
    private static void RequireHeld(Library library, Library.Opened built)
    {
        var id = built.Built.Id.ToLowerInvariant();
        var tests = Path.Combine(library.Folder, Testing.Folder) + Path.DirectorySeparatorChar;
        foreach (var file in Check.Sources(library.Folder).Where(f => !f.StartsWith(tests, StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            var forms = Evaluator.ParseFile(file, text, SourcePosition.Intern(file, text));
            if (forms is not [List { Count: > 1 } first, ..] || !Evaluator.Is(first.First, "module")
                || first[1] is not Symbol module) continue;
            var name = module.ToSyntax();
            if (name != id && !name.StartsWith(id + ".", StringComparison.Ordinal)
                || built.Built.Files.ContainsKey(ModuleNames.ToFile(name))) continue;

            var shown = Path.GetRelativePath(library.Folder, file).Replace('\\', '/');
            throw new EvalException($"pack: {shown} has the module {name}, which the package does not hold",
                module.Position)
            {
                Explain = where => new Diagnostic("Module not in the package")
                {
                    Primary = new Label(where, "the package does not hold this module, so an app could not require it"),
                    Hint = $"Embed it as {PackageLibrary.ResourceFolder}{ModuleNames.ToFile(name)}: put it in that "
                           + $"place in the folder, or add an EmbeddedResource to {Path.GetFileName(library.Csproj)}."
                }
            };
        }
    }

    // The tests are run from a copy, where a require by name finds what is in the package and not the sources.
    private static bool Test(Library library, Library.Opened built, TextWriter output, TextWriter errors, bool color)
    {
        var tests = Path.Combine(library.Folder, Testing.Folder);
        if (!Directory.Exists(tests) || Check.Sources(tests).Count == 0)
        {
            output.WriteLine($"There are no tests to run: no .lsp file in {Testing.Folder}/.");
            return true;
        }

        var temporary = Directory.CreateTempSubdirectory("lispish-pack-tests-").FullName;
        try
        {
            Folders.Copy(tests, Path.Combine(temporary, Testing.Folder));
            var said = new StringWriter();
            var failed = Testing.RunFiles(temporary, Check.Sources(temporary), built.Give, output, said, color);
            errors.Write(said.ToString().Replace("/private" + temporary + Path.DirectorySeparatorChar, "")
                .Replace(temporary + Path.DirectorySeparatorChar, ""));
            return failed == 0;
        }
        finally
        {
            Directory.Delete(temporary, recursive: true);
        }
    }
}
