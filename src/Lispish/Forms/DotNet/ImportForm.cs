namespace Lispish;

/// <summary>
/// (import Type :as Name) lets Name be written for the .NET type. (import Namespace) lets .Name call the extension methods in the namespace.
/// </summary>
internal sealed class ImportForm() : Form("import")
{
    protected override Evaluator.SpecialForm Describe() => new("(import Type :as Name), (import Namespace) or (import (Namespace Type...))", "Lets Name be written for a .NET type, or the extension methods of a namespace be called, or each type of a list be written by its name.", "Type")
    {
        Parts = [FormPart.Data("[type or namespace...]")],
        Arity = new(1, int.MaxValue, "type or namespace")
    };

    public override Step Evaluate(EvalContext context, List list)
    {
        const string usage = "import expects (import Type :as Name), (import Namespace) or (import (Namespace Type...))";
        if (list.Count == 2 && list[1] is List { Count: >= 2, First: Symbol { Package: null } group } members)
            return Step.Value(ImportTypes(context, group, members.Rest, usage));

        if (list.Count == 2 && list[1] is Symbol { Package: null } space)
        {
            if (DotNet.Children(space.Name).Count == 0) throw NotANamespace(context, space, list, usage);
            context.ImportNamespace(space.Name);
            return Step.Value(space);
        }

        if (list.Count != 4 || list[1] is not Symbol { Package: null } type
            || list[2] is not KeywordValue { Name: "as" }
            || list[3] is not Symbol { Package: null } alias || alias.Name.AsSpan().ContainsAny('.', '<'))
            throw new EvalException(usage, list.Position);

        var name = context.ExpandAliasesOrHere(type);
        DotNet.FindType(name, type.Position);
        context.DefineAlias(alias.Name, name);
        return Step.Value(alias);
    }

    // (import X), where X is not a namespace.
    private static EvalException NotANamespace(EvalContext context, Symbol written, List form, string usage)
    {
        var full = context.ExpandAliasesOrHere(written);
        var isType = DotNet.TryFindType(full, out _);
        return new EvalException(isType ? usage : $"Unknown .NET namespace: {written.Name}", form.Position)
        {
            Explain = _ =>
            {
                var label = new Label(FormErrors.PartOrForm(written, form), isType ? "this is a type" : "no namespace has this name");
                var shortName = full.Split('<')[0].Split('.')[^1];
                return new Diagnostic(isType ? "Not a namespace" : "Unknown namespace")
                {
                    Primary = label,
                    Hint = isType
                        ? $"To write a short name for the type, use :as, as in (import {full} :as {shortName})."
                        : "Write the whole name of a namespace, such as (import System.Linq)."
                };
            }
        };
    }

    // (import (Namespace Type...)) gives each type the name it has in the namespace, as Clojure's import does. A generic
    // type is imported open, so List stands for List<> and List<Todo> can be written.
    private static List ImportTypes(EvalContext context, Symbol space, List names, string usage)
    {
        var imported = new System.Collections.Generic.List<SExprBase>();
        foreach (var item in names)
        {
            if (item is not Symbol { Package: null } name || name.Name.AsSpan().ContainsAny('.', '<'))
                throw new EvalException(usage, item.Position);

            var full = $"{context.ExpandAliasesOrHere(space)}.{name.Name}";
            var found = new[] { "", "<>", "<,>", "<,,>", "<,,,>" }.Select(suffix => full + suffix)
                .FirstOrDefault(candidate => DotNet.TryFindType(candidate, out _));
            if (found is null) throw new EvalException($"Unknown .NET type: {full}", name.Position);
            context.DefineAlias(name.Name, found);
            imported.Add(name);
        }

        return new List(imported.ToArray());
    }
}
