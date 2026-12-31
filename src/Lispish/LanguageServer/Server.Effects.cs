namespace Lispish.LanguageServer;

// What an editor makes of what code does besides giving a result: the checks that it may run, the declarations of purity
// that are broken, and the effects in a dosync that running it again would repeat.
internal sealed partial class Server
{
    // The constraints that values are judged by: each with the check that was proven pure, if its own is.
    private IReadOnlyDictionary<string, Constraint> JudgingConstraints(FileInfo file, string text, SourceLists lists)
    {
        var found = new Dictionary<string, Constraint>(StringComparer.Ordinal);
        // Those of a package are not looked into, and those of a session have what may be run of them already.
        foreach (var (name, constraint) in CompleterFor(file.Uri).ConstraintsSeen(text))
            if (!constraint.IsBuiltIn) found[name] = constraint;

        foreach (var require in file.Requires)
        {
            if (_workspace.Resolve(file, require) is not { IsBuiltIn: false } module) continue;
            var exports = new Dictionary<string, Constraint>(StringComparer.Ordinal);
            foreach (var (name, constraint) in Proven(module.Text, new SourceLists(module.Text)))
                if (module.ExportList.Contains(name))
                    exports[name] = constraint;
            foreach (var (name, constraint) in RequiredLibraries.Named(require, exports)) found[name] = constraint;
        }

        foreach (var (name, constraint) in Proven(text, lists)) found[name] = constraint;
        return found;

        IEnumerable<(string Name, Constraint Constraint)> Proven(string source, SourceLists forms)
        {
            var declared = TextTypes.Constraints(source).ToList();
            if (declared.Count == 0 || FormsOf(forms) is not { } all) return [];
            var scope = Evaluator.ScopeOfText(all);
            return declared.Select(d => (d.Name, Evaluator.Judging(d.Constraint, scope)));
        }
    }

    private static IReadOnlyList<SExprBase>? FormsOf(SourceLists lists)
    {
        try
        {
            return lists.Forms;
        }
        catch (ParseException)
        {
            return null;
        }
    }

    private void WrongEffects(string text, SourceLists lists, List<Finding> findings, HashSet<(TextRange, string, string)> seen)
    {
        // Looked for only where they can be, as working it out reads the whole text again.
        if (!text.Contains("dosync", StringComparison.Ordinal) && !text.Contains("pure", StringComparison.Ordinal)) return;
        if (FormsOf(lists) is not { } forms) return;
        var scope = Evaluator.ScopeOfText(forms);

        void Report(Diagnostic diagnostic, SourcePosition position, string detail, string code, int usual)
        {
            if (SeverityOf(code, usual) is not (> 0 and var severity)) return;
            var found = Diagnostics.From(text, diagnostic, position, detail, severity, code);
            if (seen.Add((found.Range, found.Message, code))) findings.Add(found);
        }

        foreach (var error in Evaluator.BrokenPurity(forms, scope))
            Report(error.Diagnostic, error.Position, error.Detail, "not-pure", Error);
        foreach (var (diagnostic, position, message) in Evaluator.RepeatedEffects(forms, scope))
            Report(diagnostic, position, message, "dosync-effect", Warning);
    }
}
