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
    /// As <see cref="Run"/>, in a folder of its own, but an example that does not finish or that fails the host fails
    /// the build, naming it: an example left running would go on writing files after the next has begun, and the pages
    /// would silently lack what it showed. An example may write files by relative path, and the current folder is the
    /// whole process's, so nothing else may rely on it meanwhile.
    /// </summary>
    public static IReadOnlyList<PlaygroundOutput>? RunInFolder(string source, TimeSpan limit)
    {
        var before = Directory.GetCurrentDirectory();
        var folder = Directory.CreateTempSubdirectory("lispish-example").FullName;
        try
        {
            Directory.SetCurrentDirectory(folder);
            return Run(source, limit).GetAwaiter().GetResult()
                ?? throw new SiteException($"an example did not finish within {limit.TotalSeconds} seconds: {First(source)}");
        }
        catch (Exception e) when (e is not SiteException)
        {
            throw new SiteException($"an example could not be run ({e.GetType().Name}: {e.Message}): {First(source)}");
        }
        finally
        {
            Directory.SetCurrentDirectory(before);
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // what an example that did not finish still has open is left for the system to clear
            }
        }
    }

    private static string First(string source) => source.TrimStart().Split('\n')[0];
}
