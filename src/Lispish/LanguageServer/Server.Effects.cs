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
            foreach (var (name, constraint) in Proven(module, new SourceLists(module.Text)))
                if (module.ExportList.Contains(name))
                    exports[name] = constraint;
            foreach (var (name, constraint) in RequiredLibraries.Named(require, exports)) found[name] = constraint;
        }

        foreach (var (name, constraint) in Proven(file, lists)) found[name] = constraint;
        return found;

        IEnumerable<(string Name, Constraint Constraint)> Proven(FileInfo file, SourceLists forms)
        {
            var declared = TextTypes.Constraints(file.Text).ToList();
            if (declared.Count == 0 || FormsOf(forms) is not { } all) return [];
            var scope = ScopeOf(file, all);
            return declared.Select(d => (d.Name, Evaluator.Judging(d.Constraint, scope)));
        }
    }

    // Those of the session, of the file and of every file that it requires, as loading any of them declares them.
    internal Conversions JudgingConversions(FileInfo file) =>
        CompleterFor(file.Uri).DeclaredConversions(file.Text);

    // Every file that the file requires, directly or through another.
    private IEnumerable<FileInfo> RequiredFiles(FileInfo file)
    {
        var seen = new HashSet<string> { file.Uri };
        var pending = new Stack<FileInfo>([file]);
        while (pending.TryPop(out var from))
            foreach (var require in from.Requires)
            {
                if (_workspace.Resolve(from, require) is not { IsBuiltIn: false } module || !seen.Add(module.Uri)) continue;
                yield return module;
                pending.Push(module);
            }
    }

    // What a check of a file may use: its definitions, and the .NET declarations that reach it.
    private Evaluator.TextScope ScopeOf(FileInfo file, IReadOnlyList<SExprBase> forms)
    {
        if (!_scopes.TryGetValue(file, out var scope))
            _scopes.Add(file, scope = Evaluator.ScopeOfText(
                forms, RequiredForms(file), _workspace.LibrariesOf(file.Uri)?.Scope.All, _trustedPackages));
        return scope;
    }

    // Those of the files looked at in one examination, each worked out once.
    private readonly Dictionary<FileInfo, Evaluator.TextScope> _scopes = new(ReferenceEqualityComparer.Instance);

    // The forms of the program's modules that a file requires, those that they require first.
    private IEnumerable<IReadOnlyList<SExprBase>> RequiredForms(FileInfo file)
    {
        var seen = new HashSet<string> { file.Uri };
        var found = new System.Collections.Generic.List<IReadOnlyList<SExprBase>>();
        Visit(file);
        return found;

        void Visit(FileInfo from)
        {
            foreach (var require in from.Requires)
            {
                // A package's declarations are read with the package.
                if (_workspace.Resolve(from, require) is not { IsBuiltIn: false, IsPackaged: false } module
                    || !seen.Add(module.Uri))
                    continue;
                Visit(module);
                if (module.Text.Contains("declare-dotnet", StringComparison.Ordinal)
                    && FormsOf(new SourceLists(module.Text)) is { } forms)
                    found.Add(forms);
            }
        }
    }

    // Declarations of what .NET does not have, and members that two packages say different things of.
    private void WrongDeclarations(
        FileInfo file, string text, SourceLists lists, SymbolResolver resolver, Report add)
    {
        var libraries = _workspace.LibrariesOf(file.Uri)?.Scope.All;
        var declares = text.Contains("declare-dotnet", StringComparison.Ordinal);
        var packaged = libraries is { Count: > 1 };
        if (!declares && !packaged || FormsOf(lists) is not { } forms) return;
        var scope = ScopeOf(file, forms);
        var index = new TextIndex(text);

        TextRange Over(SExprBase written)
        {
            var start = index.Offset(written.Position);
            return new TextRange(start, Parser.EndOfExpression(text, start) ?? start + 1);
        }

        if (declares) Missing(forms, Over, add);
        if (!packaged) return;
        foreach (var qualified in resolver.QualifiedNames)
        {
            if (Evaluator.NamedDotNetType(qualified.Type, scope.Env) is not { } type
                || scope.Declarations.Disagreement(DotNetDeclarations.Definition(type), qualified.Member) is not { } differ)
                continue;
            add(qualified.Range,
                $"{string.Join(" and ", differ.Packages)} disagree about {qualified.Type}:{qualified.Member}; "
                + $":{differ.Effect}, the more cautious, is used",
                Warning, "declarations-differ");
        }
    }

    private void Missing(IReadOnlyList<SExprBase> forms, Func<SExprBase, TextRange> over, Report add)
    {
        foreach (var form in forms.OfType<List>())
        {
            if (form is not { IsEmpty: false, First: Symbol { Name: "declare-dotnet" or "declare-dotnet-assembly" } head })
                continue;
            DotNetDeclaration declaration;
            try
            {
                if (head.Name == "declare-dotnet-assembly")
                {
                    if (!DotNetDeclaration.Assembly(form).Holds) return;
                    continue;
                }

                declaration = DotNetDeclaration.Read(form);
            }
            // How it is written is said by the form's own check.
            catch (EvalException)
            {
                continue;
            }

            var written = declaration.Type.ToSyntax();
            if (DotNetDeclarations.Named(written) is not { } type)
            {
                if (!written.Contains('.'))
                    add(over(declaration.Type), $"declare-dotnet: write the full name of {written}, with its namespace",
                        Warning, "unknown-type");
                // Another may be of an assembly that is not loaded here.
                else if (written.StartsWith("System.", StringComparison.Ordinal))
                    add(over(declaration.Type), $"'{written}' is not a .NET type", Warning, "unknown-type",
                        advice: AdviseType(written.Split('<')[0]));
                continue;
            }

            foreach (var member in declaration.Members)
            {
                var name = member.Member!.Name;
                var known = DotNetDeclarations.MemberNames(type).ToList();
                if (name == "new" ? type.GetConstructors().Length == 0 && !type.IsValueType : !known.Contains(name))
                {
                    add(over(member.Member), $"'{written}' has no public member '{name}'", Warning, "unknown-member",
                        advice: Advice.Near(name, Suggest.Similar(name, known)));
                    continue;
                }

                if (member.Parameters is not { } parameters) continue;
                (string, string?)[] asked = [.. parameters.Select(p => (p.Name.Name, (p.Type as Symbol)?.ToSyntax()))];
                var overloads = DotNetDeclarations.Overloads(type, name);
                if (!overloads.Any(o => DeclarationSet.Matches(asked, o.GetParameters())))
                    add(over(member.Member),
                        $"no overload of {written}:{name} takes [{string.Join(' ', parameters.Select(p => p.Type is null ? p.Name.Name : $"({p.Name.Name} :type {p.Type.ToSyntax()})"))}]",
                        Warning, "unknown-member", advice: new Advice(
                            overloads.Length == 0
                                ? $"{name} is not a method, so write it without [parameters]."
                                : "It takes " + string.Join(" or ", overloads
                                    .Select(o => $"[{string.Join(' ', o.GetParameters().Select(p => p.Name))}]")
                                    .Distinct().Take(6)) + ".",
                            static (_, _) => []));
            }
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

    private void WrongEffects(FileInfo file, string text, SourceLists lists, List<Finding> findings, HashSet<(TextRange, string, string)> seen)
    {
        // Looked for only where they can be, as working it out reads the whole text again.
        if (!text.Contains("dosync", StringComparison.Ordinal) && !text.Contains("pure", StringComparison.Ordinal)) return;
        if (FormsOf(lists) is not { } forms) return;
        var scope = ScopeOf(file, forms);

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
