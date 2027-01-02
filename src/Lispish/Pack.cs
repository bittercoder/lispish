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
            if (built.Built is { Files.Count: 0, Extensions.Count: 0 })
                throw EvalException.CommandLine($"pack: {Path.GetFileName(library.Csproj)} packs nothing for Lispish",
                    "Nothing for Lispish",
                    $"Embed the modules as resources named {PackageLibrary.ResourceFolder}..., or name a C# extension "
                    + "with [assembly: LispishExtension(typeof(...))]. lispish new library shows how.");
            var looked = Check.Look(library.Folder, errors, color, built: built);
            if (looked.Errors > 0)
            {
                errors.WriteLine($"Nothing was packed: check found {Suggest.Plural(looked.Errors, "error")}. "
                                 + "Fix what is shown above, then pack again.");
                if (looked.StrictNote is { } note) errors.WriteLine(note);
                return 1;
            }

            // After check, which says what is wrong with a file that does not read.
            RequireHeld(library, built);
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

    private static Library Named(string path)
    {
        if (Project.Find(path) is not null)
            throw EvalException.CommandLine($"pack: {Project.FileName} is a program, and not a library", "Not a library",
                "Run lispish publish to make a folder that runs it.");
        if (Library.Find(path, "pack") is { } found) return found;
        throw Library.ProjectsIn(path) is [var unmarked, ..]
            ? EvalException.CommandLine($"pack: {Path.GetFileName(unmarked)} is not marked as a library", "Not marked",
                "Add this to an ItemGroup of it: <AssemblyMetadata Include=\"Lispish\" Value=\""
                + $"{VersionRequirement.ForNewProject(LispishVersion.Current)}\" />")
            : EvalException.CommandLine($"pack: there is no library in {path}", "No library",
                "Run lispish pack in the folder that holds the library's .csproj, or name that folder. "
                + "lispish new library makes one.");
    }

    // A module that is in the folder and not in the package passes its tests here, and is missing for whoever uses it.
    private static void RequireHeld(Library library, Library.Opened built)
    {
        var id = built.Built.Id;
        var tests = Path.Combine(library.Folder, Testing.Folder) + Path.DirectorySeparatorChar;
        foreach (var file in Check.Sources(library.Folder).Where(f => !f.StartsWith(tests, StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            var forms = Evaluator.ParseFile(file, text, SourcePosition.Intern(file, text));
            if (ModuleNames.Declared(forms) is not { } module) continue;
            var name = module.ToSyntax();
            if (PackageLibrary.NameInPackage(id, ModuleNames.ToFile(name)) is not null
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
        if (!Testing.FilesIn(library.Folder).Any(Testing.HasTest))
        {
            output.WriteLine($"There are no tests to run: no file in {Testing.Folder}/ has a deftest.");
            return true;
        }

        var temporary = Directory.CreateTempSubdirectory("lispish-pack-tests-").FullName;
        try
        {
            Folders.Copy(Path.Combine(library.Folder, Testing.Folder), Path.Combine(temporary, Testing.Folder));
            // Kept until the end, for the count to come after what failed.
            var (counted, said) = (new StringWriter(), new StringWriter());
            var failed = Testing.RunFiles(temporary, Testing.FilesIn(temporary), built.Give, counted, said, color);
            if (said.ToString() is { Length: > 0 } wrong)
                errors.WriteLine(Folders.FromFolder(wrong, temporary).TrimEnd());
            output.Write(counted.ToString());
            return failed == 0;
        }
        finally
        {
            Directory.Delete(temporary, recursive: true);
        }
    }
}
