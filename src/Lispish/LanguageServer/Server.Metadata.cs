namespace Lispish.LanguageServer;

// What is wrong with (:meta ...), as far as the text can tell: an unknown key, a wrong place, a repeat and a value that
// is not written out. The types of the values are judged as the arguments of any call are.
internal sealed partial class Server
{
    private void WrongMetadata(FileInfo file, string text, SourceLists lists, ProgramNames names, List<Finding> findings,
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

        var keys = MetaKeysOf(file, lists);

        void Report(EvalException error)
        {
            if (SeverityOf("metadata", Error) is not (> 0 and var severity)) return;
            var found = Diagnostics.From(text, error.Diagnostic, error.Position, error.Detail, severity, "metadata");
            // This says more of an unknown key than that its name is not defined.
            findings.RemoveAll(f => f.Range == found.Range && f.Code == "undefined-symbol");
            if (seen.Add((found.Range, found.Message, "metadata"))) findings.Add(found);
        }

        void Judge(SExprBase clause, string target, bool attributes)
        {
            if (!MetaClause.Is(clause)) return;
            var given = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in ((List)clause).Rest)
                try
                {
                    var (head, call) = Evaluator.MetaEntry(entry);
                    if (keys.TryGetValue(head.Name, out var key))
                    {
                        if (!key.Targets.Contains(target)) throw Evaluator.WrongMetaTarget(head, key.Targets, target);
                        if (!key.Repeats && !given.Add(head.Name)) throw Evaluator.RepeatedMetaKey(head);
                        foreach (var argument in call.Rest) Evaluator.RequireLiteral(argument);
                    }
                    // An attribute is .NET's, and a name with a capital or a dot may be one that is not loaded here.
                    else if (head.Name.Contains('.') || char.IsUpper(head.Name[0]) && attributes) continue;
                    else if (names.Complete) throw Evaluator.UnknownMetaKey(head, keys.Keys);
                }
                catch (EvalException e)
                {
                    Report(e);
                }
        }

        foreach (var form in forms.OfType<List>()) Visit(form);

        void Visit(List form)
        {
            if (form is { IsEmpty: false, First: KeywordValue { Name: "meta" } }) return;
            if (form is { Count: >= 2, First: Symbol head }) Definition(form, Evaluator.Unprefixed(head.Name));
            foreach (var inner in form.OfType<List>()) Visit(inner);
        }

        void Definition(List form, string head)
        {
            var target = head switch
            {
                _ when DefinitionHeads.IsDefn(head) => "function",
                "def" => "value",
                "defmacro" => "macro",
                "defrecord" => "record",
                "defunion" => "union",
                "defenum" => "enum",
                "defclass" or "definterface" or "defendpoints" => "class",
                _ => null
            };
            if (target is null) return;
            var items = form.ToArray();
            // Elsewhere (:meta x) is code.
            var after = target == "class" ? items.Skip(2) : items.Skip(2).Take(items.Length > 3 ? 2 : 0).Where(MetaClause.IsClause);
            foreach (var item in after) Judge(item, target, attributes: target == "class");

            switch (head)
            {
                case "defrecord":
                    foreach (var field in items.Skip(2).Select(BindingList.Items).OfType<List>().SelectMany(l => l)) Last(field, "field");
                    break;
                case "defenum":
                    foreach (var value in items.Skip(2)) Last(value, "enum-value");
                    break;
                case "defunion":
                    foreach (var item in items.Skip(2).Where(i => !MetaClause.Is(i))) Last(item, "case");
                    break;
                case "defclass" or "definterface" or "defendpoints":
                    foreach (var member in items.Skip(2).OfType<List>().Where(m => !MetaClause.Is(m))) Member(member);
                    break;
                default:
                    if (DefinitionHeads.IsDefn(head) && form.Count > DefnLayout.ParametersAt(form)
                        && BindingList.Items(form[DefnLayout.ParametersAt(form)]) is { } parameters)
                        foreach (var parameter in parameters) Last(parameter, "parameter");
                    break;
            }
        }

        void Last(SExprBase written, string target)
        {
            if (MetaClause.Strip(written).Clause is { } clause) Judge(clause, target, attributes: false);
        }

        void Member(List member)
        {
            if (member.IsEmpty) return;
            var target = member.First is Symbol { Name: "property" or "event" or "field" } ? "field" : "function";
            var field = member.First is Symbol { Name: "field" };
            foreach (var item in member.Rest)
                if (MetaClause.Is(item)) Judge(item, target, attributes: !field);
                else if (BindingList.Items(item) is { } parameters)
                    foreach (var parameter in parameters)
                        if (MetaClause.Strip(parameter).Clause is { } said) Judge(said, "parameter", attributes: true);
        }
    }

    // The keys that a file can name: the built-in ones, and those that it and what it requires declare.
    private Dictionary<string, (string[] Targets, bool Repeats)> MetaKeysOf(FileInfo file, SourceLists source)
    {
        var keys = Evaluator.BuiltInMetaKeys.ToDictionary(
            k => k.Key, k => (k.Value.Targets.ToArray(), k.Value.Repeats), StringComparer.Ordinal);
        Declared(source, "");
        foreach (var require in file.Requires)
            if (_workspace.Resolve(file, require) is { IsBuiltIn: false } module)
                Declared(new SourceLists(module.Text), require.Alias is { } alias ? alias + "/" : "");
        if (Session is not null)
            foreach (var (name, value) in Session.Bindings())
                if (value is MetaKey key) keys.TryAdd(name, ([.. key.Targets], key.Repeats));
        return keys;

        void Declared(SourceLists lists, string qualifier)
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

            foreach (var form in forms.OfType<List>())
                if (form is { IsEmpty: false, First: Symbol { Name: "defmeta" } })
                    try
                    {
                        var (name, _, _, targets, repeats) = Evaluator.ReadDefmeta(form);
                        keys[qualifier + name.Name] = ([.. targets], repeats);
                    }
                    catch (EvalException)
                    {
                        // Reported where it is declared.
                    }
        }
    }
}
