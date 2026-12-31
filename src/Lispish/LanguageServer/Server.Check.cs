namespace Lispish.LanguageServer;

// What lispish check asks of the server, which it uses as it is, with no client.
internal sealed partial class Server
{
    /// <param name="make">What makes the evaluator that is asked what names there are, which a host may add to.</param>
    /// <param name="libraries">What the packages give, where they have been loaded.</param>
    public static Server ForCheck(Func<Evaluator> make, ProjectLibraries? libraries = null, Environment? session = null)
    {
        var server = new Server(new JsonRpc(Stream.Null, Stream.Null)) { _make = make, Session = session };
        if (libraries is not null) server._workspace.LibrariesFor = _ => libraries;
        return server;
    }

    /// <summary>Takes in the source files under a folder.</summary>
    public void Folder(string folder) => _workspace.AddFolder(new Uri(folder).AbsoluteUri);

    /// <summary>Takes in a file and what it requires and loads.</summary>
    public void Reach(string file) => _workspace.Reach(file);

    public (string Text, IReadOnlyList<Finding> Findings) Check(string file)
    {
        var uri = new Uri(file).AbsoluteUri;
        // What could not be read while indexing is read again, for what is wrong to be said.
        if (_workspace.Find(uri) is not { } found) _workspace.SetOpen(uri, File.ReadAllText(file));
        var text = _workspace.Find(uri)!.Text;
        return (text, Examine(uri, text));
    }

    /// <summary>Takes the person's settings, as an editor sends them.</summary>
    public void Settings(System.Text.Json.Nodes.JsonNode? settings) => ApplySettings(settings);

    /// <summary>What is found in a text that is not in any file.</summary>
    public IReadOnlyList<Finding> CheckText(string uri, string text)
    {
        _workspace.SetOpen(uri, text);
        return Examine(uri, text);
    }
}
