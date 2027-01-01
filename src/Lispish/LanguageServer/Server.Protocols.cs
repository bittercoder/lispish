namespace Lispish.LanguageServer;

// What a file and what it requires say of protocols, as read from their text.
internal sealed partial class Server
{
    // Every list within the forms of a file and of what it requires, however far, each with whether the file wrote it.
    private IEnumerable<(List List, bool Own)> ListsWithin(FileInfo file, SourceLists source)
    {
        var seen = new HashSet<string> { file.Uri };
        var pending = new Queue<(FileInfo File, SourceLists Lists)>([(file, source)]);
        while (pending.TryDequeue(out var next))
        {
            foreach (var require in next.File.Requires)
                if (_workspace.Resolve(next.File, require) is { IsBuiltIn: false } required && seen.Add(required.Uri))
                    pending.Enqueue((required, Parsed(required)));

            IReadOnlyList<SExprBase> forms;
            try
            {
                forms = next.Lists.Forms;
            }
            catch (ParseException)
            {
                continue;
            }

            var within = new Stack<List>(forms.OfType<List>());
            while (within.TryPop(out var list))
            {
                yield return (list, ReferenceEquals(next.File, file));
                foreach (var inner in list.OfType<List>()) within.Push(inner);
            }
        }
    }

    private static bool Declares(List form, string protocol) =>
        form is { Count: > 1, First: Symbol { Name: "defprotocol" } } && form[1] is Symbol name && name.Name == protocol;

    // The type that a function of a protocol is declared to return, as written, and whether the file itself wrote it.
    private (SExprBase? Returns, bool Own) ProtocolResult(FileInfo file, SourceLists source, string protocol, string function)
    {
        foreach (var (form, own) in ListsWithin(file, source))
        {
            if (!Declares(form, protocol)) continue;
            foreach (var signature in form.Skip(2).OfType<List>())
                if (signature is { Count: > 1, First: Symbol name } && name.Name == function)
                    try
                    {
                        return (Evaluator.ReadSignature(signature).Returns, own);
                    }
                    catch (EvalException)
                    {
                        // The form's own check says what is wrong with it.
                        return (null, own);
                    }
        }

        return (null, false);
    }

    // The types that a function of a protocol is declared to take, as written, where it declares any.
    private SExprBase?[]? ProtocolParameters(FileInfo file, SourceLists source, string protocol, string function)
    {
        foreach (var (form, _) in ListsWithin(file, source))
        {
            if (!Declares(form, protocol)) continue;
            foreach (var signature in form.Skip(2).OfType<List>())
                if (signature is { Count: > 1, First: Symbol name } && name.Name == function)
                    try
                    {
                        return Evaluator.ReadSignature(signature).Types;
                    }
                    catch (EvalException)
                    {
                        return null;
                    }
        }

        return null;
    }

    // The types, by the names that extend writes for them, that are given a protocol, or null where the program does not
    // declare it, as one of the language's is given to types that no text shows.
    private HashSet<string>? Extended(FileInfo file, SourceLists source, string protocol)
    {
        var declared = false;
        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (form, _) in ListsWithin(file, source))
        {
            declared |= Declares(form, protocol);
            if (form is { Count: > 2, First: Symbol { Name: "extend" } } && form[2] is Symbol name
                && name.Name.Split('/')[^1] == protocol)
                types.Add(form[1].ToSyntax().Split('/')[^1]);
        }

        return declared ? types : null;
    }
}
