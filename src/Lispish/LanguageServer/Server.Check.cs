namespace Lispish.LanguageServer;

// What lispish check asks of the server, which it uses as it is, with no client.
internal sealed partial class Server
{
    public static Server ForCheck(string folder)
    {
        var server = new Server(new JsonRpc(Stream.Null, Stream.Null));
        server._workspace.AddFolder(new Uri(folder).AbsoluteUri);
        return server;
    }

    public IReadOnlyList<Finding> Check(string file, string text)
    {
        var uri = new Uri(file).AbsoluteUri;
        _workspace.SetOpen(uri, text);
        return Examine(uri, text);
    }
}
