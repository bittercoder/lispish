namespace Lispish.LanguageServer;

// Names of types that hide a built-in one, or that two imports both give.
internal sealed partial class Server
{
    private static readonly HashSet<string> DeclaresType = new(StringComparer.Ordinal)
        { "defrecord", "defunion", "defenum", "deftype", "defclass", "definterface", "defexception", "defprotocol" };

    private void TypeNamings(string text, SourceLists lists, Syntax syntax, List<Finding> findings, Report add)
    {
        var index = new TextIndex(text);
        var imported = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var node in syntax.Top)
        {
            if (node.Head is not { } head || lists.At(node.Start) is not { Count: >= 2 } form) continue;
            var word = text[head.Start..head.End];
            if (DeclaresType.Contains(word) && form[1] is Symbol { Position.IsKnown: true } declared
                && TypeNaming.Hides(declared.Name, null))
                Hidden(declared);

            foreach (var (name, full) in TypeAliases.In(form))
            {
                if (imported.TryGetValue(name.Name, out var taken) && TypeNaming.Clash(taken, full))
                    Clashes(name, taken, full, form.Count == 2 && form[1] is Symbol whole ? whole : null);
                imported[name.Name] = full;
                if (TypeNaming.Hides(name.Name, full) && name.Position.IsKnown) Hidden(name);
            }
        }

        void Hidden(Symbol name)
        {
            var start = index.Offset(name.Position);
            add(new TextRange(start, start + name.Name.Length), TypeNaming.HidingMessage(name.Name), Warning, "shadowed-type");
        }

        void Clashes(Symbol name, string taken, string full, Symbol? alone)
        {
            var error = TypeNaming.Clashing(name.Name, taken, full, alone ?? name, alone is not null);
            if (SeverityOf("clashing-import", Error) is > 0 and var severity)
                findings.Add(Diagnostics.From(text, error.Diagnostic, error.Position, error.Detail, severity, "clashing-import"));
        }
    }
}
