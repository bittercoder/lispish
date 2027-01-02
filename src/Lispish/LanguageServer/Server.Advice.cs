namespace Lispish.LanguageServer;

// What a warning can offer to put it right.
internal sealed partial class Server
{
    // The built-in module that exports the name, or what to write for one from another language, or a name that is near
    // among what can be used where it is written.
    private Advice? AdviseName(FileInfo file, string name, TextRange use, Syntax syntax, SymbolResolver resolver,
        HashSet<string> known)
    {
        if (AdviseRefer(file, name, syntax) is { } refer) return refer;
        var around = syntax.Top.FirstOrDefault(n => n.Start <= use.Start && use.End <= n.End);
        var locals = resolver.Uses.Where(u => u.IsLocal && u.IsDeclaration && around is not null
            && around.Start <= u.Range.Start && u.Range.End <= around.End).Select(u => u.Name);
        var near = Advice.Near(name, Suggest.Similar(name, known.Concat(GlobalNames).Concat(locals)));

        var module = Libraries.Names.FirstOrDefault(m => Workspace.BuiltIn(m)?.Exports.Contains(name) == true);
        if (module is null)
            return ForeignNames.Hint(name) is { } foreign ? new Advice(foreign, (_, _) => []) : near;

        var require = $"(require {module} :refer ({name}))";
        return new Advice(
            $"The module {module} exports {name}: {require}" + (near?.Hint is { } meant ? "\n" + meant : ""),
            (text, range) =>
            {
                var at = AfterModuleForm(text);
                var add = new DocumentFix($"Add {require}", Confidence.Likely, [(at, at, require + "\n")]);
                return [add, .. near?.Fixes(text, range) ?? []];
            });
    }

    // For a name that a module exports, where the file requires the module without an alias.
    private Advice? AdviseRefer(FileInfo file, string name, Syntax syntax)
    {
        foreach (var require in file.Requires)
        {
            if (require.IsLoad || require.Alias is not null || require.Refer.Any(r => r.Name == name || r.Local == name)
                || _workspace.Resolve(file, require) is not { ModuleName: { } module } target
                || !target.Exports.Contains(name))
                continue;
            var written = require.ByName ? module : $"\"{require.Target}\"";
            var referred = string.Join(' ', require.Refer.Select(r => r.Name).Append(name));
            var corrected = $"(require {written} :refer ({referred}))";
            // The require may also rename, which a require written out here would leave out.
            var how = require.Refer.Any(r => r.Local != r.Name) ? $"Add {name} to the :refer list of the require." : corrected;
            return new Advice($"The module {module} exports {name}: {how}", (text, _) => ReferEdit(text, syntax, written, name) is { } edit
                ? [new DocumentFix($"Write {corrected}", Confidence.Likely, [edit])]
                : []);
        }

        return null;
    }

    // Adds a name to the :refer list of a require, or the list to a require that has only a path.
    private static (int Start, int End, string NewText)? ReferEdit(string text, Syntax syntax, string written, string name)
    {
        foreach (var node in syntax.Top)
        {
            if (node.Children is not [var head, var path, ..] || Word(text, head) != "require" || Word(text, path) != written)
                continue;
            if (node.Children.Count == 2) return (path.End, path.End, $" :refer ({name})");
            for (var i = 2; i + 1 < node.Children.Count; i++)
                if (Word(text, node.Children[i]) == ":refer" && node.Children[i + 1] is { Kind: NodeKind.List } list)
                    return (list.End - 1, list.End - 1, list.Children.Count == 0 ? name : " " + name);
        }

        return null;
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
