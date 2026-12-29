using System.Diagnostics;
using Lispish.Site;

// Builds the site: the pages of site/, and the runtime that their examples run on.
//   dotnet run --project src/Lispish.Site [-- --output <folder>] [--no-runtime]
const string Usage = "Usage: Lispish.Site [--output <folder>] [--no-runtime] [--preview <released site>]";

string? output = null;
string? released = null;
var withRuntime = true;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--no-runtime") withRuntime = false;
    else if (args[i] == "--preview" && i + 1 < args.Length) released = Path.GetFullPath(args[++i]);
    else if (args[i] == "--output" && i + 1 < args.Length) output = Path.GetFullPath(args[++i]);
    else
    {
        Console.Error.WriteLine(Usage);
        return 2;
    }
}

var repository = new DirectoryInfo(Directory.GetCurrentDirectory());
while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "Lispish.slnx")))
    repository = repository.Parent;
if (repository is null)
{
    Console.Error.WriteLine("Run this from within the Lispish repository.");
    return 2;
}

var artifacts = Path.Combine(repository.FullName, "artifacts");
output ??= Path.Combine(artifacts, "site");

try
{
    var source = Path.Combine(repository.FullName, "site");
    var examples = Path.Combine(repository.FullName, "examples", "playground");
    // So that a mistake in a page or an example is heard of before the runtime has been published.
    SiteBuilder.Load(source);
    PlaygroundExamples.Load(examples);
    var runtime = withRuntime ? Publish(Path.Combine(artifacts, "wasm")) : null;
    // Each example is run for what it shows, which the pages hold, so that they are right before the runtime loads.
    SiteBuilder.Build(source, output, runtime, run: code => ExampleRunner.RunInFolder(code, TimeSpan.FromSeconds(30)),
        released: released, examples: examples);
}
catch (SiteException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

Console.WriteLine($"The site is in {output}");
return 0;

// Returns the wwwroot of what was published. The folder is emptied first, so that nothing stale is left in it.
string Publish(string folder)
{
    if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);

    var project = Path.Combine(repository.FullName, "src", "Lispish.Wasm");
    using var process = Process.Start("dotnet", ["publish", project, "-c", "Release", "-o", folder]);
    process.WaitForExit();
    return process.ExitCode == 0
        ? Path.Combine(folder, "wwwroot")
        : throw new SiteException("The runtime could not be published");
}
