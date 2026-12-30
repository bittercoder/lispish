namespace Lispish.LanguageServer;

/// <summary>The names that import gives to types, as far as the text of the workspace says them.</summary>
internal sealed partial class Server
{
    // Those that the files a document requires define, by the name the document writes.
    private IReadOnlyDictionary<string, string> ImportedAliases(string uri) =>
        _workspace.Find(uri) is { } file ? _crossFile.ImportedAliases(file) : new Dictionary<string, string>();

    // A resolver that knows the aliases a document has from other files, as well as its own.
    private SymbolResolver? ResolverOf(string uri, string text) =>
        SymbolResolver.TryCreate(text, FormsFor(uri), ImportedAliases(uri).Keys);

    // A resolver for help with a text that may be half written: it knows the names of the forms that parse. It is not for
    // what needs every use of a name, such as renaming.
    private SymbolResolver? EditingResolverOf(string uri, string text) => ResolverOf(uri, HalfWritten.Of(text).Readable);

    // The definition of a type alias that a name in a document stands for, its own or one it requires.
    private (FileInfo? File, Definition Definition)? AliasNamed(string uri, string text, string name)
    {
        if (Definitions.Find(text, FormsFor(uri)).FirstOrDefault(d => d.Name == name && d.Aliased is not null) is { } own)
            return (_workspace.Find(uri), own);
        return _workspace.Find(uri) is { } file && _crossFile.OriginOf(file, name) is { } origin
            && origin.File.Definitions.FirstOrDefault(d => d.Name == origin.Name && d.Aliased is not null) is { } there
                ? (origin.File, there)
                : null;
    }
}
