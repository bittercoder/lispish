namespace Lispish.LanguageServer;

// What a warning can offer to put it right.
internal sealed partial class Server
{
    // The built-in module that exports the name, or what to write for one from another language, or a name that is near
    // among what can be used where it is written.
    private Advice? AdviseName(string name, TextRange use, Syntax syntax, SymbolResolver resolver, HashSet<string> known)
    {
        var around = syntax.Top.FirstOrDefault(n => n.Start <= use.Start && use.End <= n.End);
        var locals = resolver.Uses.Where(u => u.IsLocal && u.IsDeclaration && around is not null
            && around.Start <= u.Range.Start && u.Range.End <= around.End).Select(u => u.Name);
        var near = Advice.Near(name, Suggest.Similar(name, known.Concat(GlobalNames).Concat(locals)));

        var module = Libraries.Names.FirstOrDefault(m => _workspace.BuiltIn(m)?.Exports.Contains(name) == true);
        if (module is null)
            return ForeignNames.Hint(name) is { } foreign ? new Advice(foreign, (_, _) => []) : near;

        var require = $"(require {module} :refer ({name}))";
        return new Advice(
            (near?.Hint is { } meant ? meant + "\n" : "") + $"The module {module} exports {name}: {require}",
            (text, range) =>
            {
                var at = AfterModuleForm(text);
                var add = new DocumentFix($"Add {require}", Confidence.Likely, [(at, at, require + "\n")]);
                return [.. near?.Fixes(text, range) ?? [], add];
            });
    }

    // The start of the file, or of the line after the module form that has to come first.
    private static int AfterModuleForm(string text)
    {
        if (Syntax.Of(text).Top.FirstOrDefault() is not { Kind: NodeKind.List, Children: [{ } head, ..] } first
            || Word(text, head) != "module")
            return 0;
        var newline = text.IndexOf('\n', first.End);
        return newline < 0 ? text.Length : newline + 1;
    }

    private static Advice? AdviseType(string name) =>
        Advice.Near(name, DotNet.TypesNamed(name[(name.LastIndexOf('.') + 1)..]));
}
