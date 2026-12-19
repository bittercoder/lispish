using Lispish.Playground;

namespace Lispish.Site;

/// <summary>Runs examples as the browser does, for what they show, so that the pages can be written with it.</summary>
public static class ExampleRunner
{
    /// <summary>What the example showed, or null if it did not finish within the limit.</summary>
    public static async Task<IReadOnlyList<PlaygroundOutput>?> Run(string source, TimeSpan limit)
    {
        var shown = new List<PlaygroundOutput>();
        var run = Task.Run(() => new PlaygroundSession(output =>
        {
            lock (shown) shown.Add(output);
        }).RunAsync(source));

        if (await Task.WhenAny(run, Task.Delay(limit)) != run) return null;
        await run;
        lock (shown) return shown.ToList();
    }

    /// <summary>
    /// As <see cref="Run"/>, in a folder of its own, since an example may write files by relative path. The current
    /// folder is the whole process's, so nothing else may rely on it meanwhile.
    /// </summary>
    public static IReadOnlyList<PlaygroundOutput>? RunInFolder(string source, TimeSpan limit)
    {
        var before = Directory.GetCurrentDirectory();
        var folder = Directory.CreateTempSubdirectory("lispish-example").FullName;
        try
        {
            Directory.SetCurrentDirectory(folder);
            return Run(source, limit).GetAwaiter().GetResult();
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // what an example that did not finish still has open is left for the system to clear
            }
        }
    }
}
