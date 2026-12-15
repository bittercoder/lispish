namespace Lispish.LanguageServer.Tests;

/// <summary>A folder on disk with files in it, for tests that need a workspace.</summary>
internal sealed class TempWorkspace : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lispish-ws-" + Guid.NewGuid().ToString("N"));

    public TempWorkspace(params (string File, string Text)[] files)
    {
        Directory.CreateDirectory(Path);
        foreach (var (file, text) in files) Write(file, text);
    }

    public string RootUri => new Uri(Path + "/").AbsoluteUri.TrimEnd('/');

    public string UriOf(string file) => new Uri(System.IO.Path.Combine(Path, file)).AbsoluteUri;

    public void Write(string file, string text)
    {
        var full = System.IO.Path.Combine(Path, file);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    public void Delete(string file) => File.Delete(System.IO.Path.Combine(Path, file));

    public void Dispose() => Directory.Delete(Path, true);
}
