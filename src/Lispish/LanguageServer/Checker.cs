namespace Lispish.LanguageServer;

// What is asked about code by whatever is not an editor's client: lispish check, the forms that a program or a REPL asks
// with, and completion. It answers from a server that has no client.
internal sealed class Checker
{
    private readonly Server _server;

    /// <param name="make">What makes the evaluator that is asked what names there are, which a host may add to.</param>
    /// <param name="libraries">What the packages give, where they have been loaded.</param>
    /// <param name="session">The scope whose names the code may use beside its own.</param>
    /// <param name="libraryClaims">Whether what a function of the library says it returns is taken.</param>
    /// <param name="strict">Whether every text is held to strict mode, whatever it says.</param>
    public Checker(Func<Evaluator> make, ProjectLibraries? libraries = null, Environment? session = null,
        bool libraryClaims = true, bool strict = false)
    {
        _server = Server.ForCheck(make, libraries, session, libraryClaims);
        if (strict) _server.AsStrict();
    }

    /// <summary>Takes in the source files under a folder.</summary>
    public void Folder(string folder) => _server.Folder(folder);

    /// <summary>
    /// Takes in a file and what it requires and loads, and gives the paths of those taken in, the file's own first. What
    /// packages and Lispish ship is not among them.
    /// </summary>
    public IReadOnlyList<string> Reach(string file) => _server.Reach(file);

    public (string Text, IReadOnlyList<Finding> Findings) Check(string file) => _server.Check(file);

    /// <summary>What is found in a text that is not in any file.</summary>
    public IReadOnlyList<Finding> CheckText(string text) => _server.CheckText("file:///check.lsp", text);

    /// <summary>What an editor shows of the name at an offset of a text that is not in any file.</summary>
    public (TextRange Range, string Markdown)? Hover(string text, int offset) =>
        _server.HoverText("file:///check.lsp", text, offset);

    /// <summary>The known types in a text, which is not in any file, that do not fit entirely where they are used.</summary>
    public IReadOnlyList<Judgement> Judgements(string text)
    {
        var found = new System.Collections.Generic.List<Judgement>();
        _server.OnJudged = found.Add;
        try
        {
            CheckText(text);
        }
        finally
        {
            _server.OnJudged = null;
        }

        return found;
    }

    public Inferred? TypeAt(string text, int offset,
        Func<SExprBase, string, Inference, Func<string, Inferred?>, Inferred?>? foreign = null) =>
        _server.TypeAt(text, offset, foreign);

    public IReadOnlyList<TypeExpr?> TypesAt(string text, int offset,
        Func<SExprBase, string, Inference, Func<string, Inferred?>, Inferred?> foreign) =>
        _server.TypesAt(text, offset, foreign);

    public string? ResultWorked(string text, string name) => _server.ResultWorked("file:///asked.lsp", text, name);

    public string? ResultShown(string name, ClosureValue closure) => _server.ResultShown(name, closure);

    public Inferred? ResultOfClosure(string name, ClosureValue closure) => _server.ResultOfClosure(name, closure);
}
