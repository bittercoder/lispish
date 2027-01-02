using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

// What the checker asks of the server, which is used as it is, with no client.
internal sealed partial class Server
{
    /// <param name="make">What makes the evaluator that is asked what names there are, which a host may add to.</param>
    /// <param name="libraries">What the packages give, where they have been loaded.</param>
    public static Server ForCheck(Func<Evaluator> make, ProjectLibraries? libraries = null, Environment? session = null,
        bool libraryClaims = true)
    {
        var server = new Server(new JsonRpc(Stream.Null, Stream.Null)) { _make = make, Session = session, LibraryClaims = libraryClaims };
        if (libraries is not null) server._workspace.LibrariesFor = _ => libraries;
        return server;
    }

    /// <summary>Takes in the source files under a folder.</summary>
    public void Folder(string folder) => _workspace.AddFolder(new Uri(folder).AbsoluteUri);

    /// <summary>Takes in a file and what it requires and loads.</summary>
    public IReadOnlyList<string> Reach(string file) => _workspace.Reach(file);

    public (string Text, IReadOnlyList<Finding> Findings) Check(string file)
    {
        var uri = new Uri(file).AbsoluteUri;
        // What could not be read while indexing is read again, for what is wrong to be said.
        if (_workspace.Find(uri) is not { } found) _workspace.SetOpen(uri, File.ReadAllText(file));
        var text = _workspace.Find(uri)!.Text;
        return (text, Examine(uri, text));
    }

    /// <summary>What is found in a text that is not in any file.</summary>
    public IReadOnlyList<Finding> CheckText(string uri, string text)
    {
        Take(uri, text);
        return Examine(uri, text);
    }

    // Half-written code is read as it is for what is found in it.
    public (TextRange Range, string Markdown)? HoverText(string uri, string written, int offset)
    {
        var closed = AsWritten.Of(written);
        var text = closed.Text;
        offset = closed.Moved(offset);
        Take(uri, text);
        _documents[uri] = text;
        var index = new TextIndex(text);
        var (line, character) = index.PositionOf(offset);
        var shown = Hover(new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = uri },
            ["position"] = new JsonObject { ["line"] = line, ["character"] = character }
        });
        if (shown?["range"] is not { } range) return null;
        int At(string end) => index.Offset((int)range[end]!["line"]!, (int)range[end]!["character"]!);
        return (new TextRange(closed.Written(At("start")), closed.Written(At("end"))),
            (string)shown["contents"]!["value"]!);
    }

    // There is no client whose messages would say when what was worked out of the old text is to be dropped.
    private void Take(string uri, string text)
    {
        _workspace.SetOpen(uri, text);
        _formsFor.Clear();
    }
}
