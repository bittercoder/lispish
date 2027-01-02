namespace Lispish.LanguageServer;

// Constraints that other files declare, and what is wrong with the use of a program's own where a type is written. The
// built-in ones are judged by the form's own check.
internal sealed partial class Server
{
    // Read from the text of each file that is required, without running it.
    private IEnumerable<UserConversion> RequiredConversions(string uri) =>
        _workspace.Find(uri) is { } file ? RequiredFiles(file).SelectMany(module => TextTypes.Conversions(module.Text)) : [];

    private IEnumerable<(string Name, Constraint Constraint)> RequiredConstraints(string uri)
    {
        if (_workspace.Find(uri) is not { } file) yield break;
        foreach (var require in file.Requires)
        {
            if (_workspace.Resolve(file, require) is not { IsBuiltIn: false } module) continue;
            var exports = new Dictionary<string, Constraint>(StringComparer.Ordinal);
            foreach (var (name, constraint) in TextTypes.Constraints(module.Text))
                if (module.ExportList.Contains(name))
                    exports[name] = constraint;
            foreach (var found in RequiredLibraries.Named(require, exports)) yield return found;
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

        // Only where a type is written, as a call may be given :type too.
        var index = new TextIndex(text);
        var types = TypePlace.Written(text, Syntax.Of(text).Top).Select(n => n.Start).ToHashSet();

        void Visit(SExprBase written)
        {
            if (written.Position.IsKnown && types.Contains(index.Offset(written.Position))) Judge(written);
            else if (written is List list)
                foreach (var inner in list) Visit(inner);
            else if (written is VectorValue vector)
                foreach (var inner in vector.Items) Visit(inner);
        }

        foreach (var form in forms) Visit(form);

        // The fields of a record are typed too.
        foreach (var record in forms.OfType<List>().Where(f => f is { IsEmpty: false, First: Symbol { Name: "defrecord" } }))
        foreach (var field in record.Skip(2).Select(BindingList.Items).OfType<List>().SelectMany(fields => fields))
            if (TypeSyntax.IsAnnotated(field)) Judge(TypeSyntax.Split((List)field).Type);
    }
}
