namespace Lispish.LanguageServer;

// Constraints that other files declare, and what is wrong with the use of a program's own where a type is written. The
// built-in ones are judged by the form's own check.
internal sealed partial class Server
{
    // Read from the text of each file that is required, without running it.
    private IEnumerable<(string Name, Constraint Constraint)> RequiredConstraints(string uri)
    {
        if (_workspace.Find(uri) is not { } file) yield break;
        foreach (var require in file.Requires)
        {
            if (_workspace.Resolve(file, require) is not { IsBuiltIn: false } module) continue;
            foreach (var (name, constraint) in TextTypes.Constraints(module.Text))
            {
                if (!module.ExportList.Contains(name)) continue;
                if (require.Alias is { } alias) yield return ($"{alias}/{name}", constraint);
                else if (require.Refer.Count == 0) yield return (name, constraint);
                foreach (var referred in require.Refer.Where(r => r.Name == name))
                    yield return (referred.Local, constraint);
            }
        }
    }

    private void WrongConstraints(string uri, string text, SourceLists lists, ProgramNames names, List<Finding> findings,
        HashSet<(TextRange, string, string)> seen)
    {
        IReadOnlyList<SExprBase> forms;
        try
        {
            forms = lists.Forms;
        }
        catch (ParseException)
        {
            return;
        }

        var known = CompleterFor(uri).ConstraintsSeen(text);

        void Report(EvalException error)
        {
            if (SeverityOf("wrong-type", Error) is not (> 0 and var severity)) return;
            var found = Diagnostics.From(text, error.Diagnostic, error.Position, error.Detail, severity, "wrong-type");
            if (seen.Add((found.Range, found.Message, "wrong-type"))) findings.Add(found);
        }

        void Judge(SExprBase type)
        {
            try
            {
                // What only the program can tell of a name is taken to be anything.
                TypeSyntax.Read(type, symbol => Evaluator.TypeWithoutRunning(symbol, Session) ?? TypeExpr.Any,
                    name => known.GetValueOrDefault(name),
                    // Where a file cannot be followed, an unknown constraint may be declared in it.
                    error => { if (names.Complete || known.ContainsKey(Constrained(error))) Report(error); });
            }
            catch (EvalException)
            {
                // Said by the form's own check, and by what reads the types of a call.
            }
        }

        static string Constrained(EvalException error) => error.Detail.Split(' ')[0].TrimStart(':');

        void Visit(List form)
        {
            if (TypeSyntax.IsAnnotated(form) && form[form.Count - 2] is KeywordValue) Judge(form[form.Count - 1]);
            if (form is { Count: >= 3, First: Symbol { Name: var word } })
            {
                if (word == "deftype") Judge(form[form.Count - 1]);
                else if (ResultIn(word, form) is { } result) Judge(result);
            }

            foreach (var inner in form)
                switch (inner)
                {
                    case List list:
                        Visit(list);
                        break;
                    case VectorValue vector:
                        foreach (var item in vector.Items.OfType<List>()) Visit(item);
                        break;
                }
        }

        foreach (var form in forms.OfType<List>()) Visit(form);
    }
}
