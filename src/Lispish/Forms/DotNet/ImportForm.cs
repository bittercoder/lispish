namespace Lispish;

/// <summary>
/// (import Type :as Name) lets Name be written for the .NET type, and (import Namespace.Type) its own name. (import Namespace) lets .Name call the extension methods in the namespace.
/// </summary>
internal sealed class ImportForm() : BuiltInForm("import")
{
    private const string Usage =
        "import expects (import Type :as Name), (import Type), (import Namespace) or (import (Namespace Type...))";

    protected override Evaluator.SpecialForm Describe() => new("(import Type :as Name), (import Type), (import Namespace) or (import (Namespace Type...))", "Lets a .NET type be written by its own name or another, or the extension methods of a namespace be called.", "Type")
    {
        Check = static (_, form) => Check(form),
        Parts = [FormPart.Data("[type or namespace...]")],
        Arity = new(1, int.MaxValue, "type or namespace")
    };

    // The shapes that Evaluate reads, so that check reports any other.
    private static void Check(List form)
    {
        if (form.Count == 2 && form[1] is List { Count: >= 2, First: Symbol { Package: null } } names
            && names.Rest.FirstOrDefault(n => !IsPlainName(n)) is { } bad)
            throw Evaluator.Misshapen(Usage, form, bad, "this is not a type's own name");

        var fits = form.Count switch
        {
            2 => form[1] is Symbol { Package: null } or List { Count: >= 2, First: Symbol { Package: null } },
            4 => form[1] is Symbol { Package: null } && form[2] is KeywordValue { Name: "as" } && IsPlainName(form[3]),
            _ => false
        };
        if (!fits) throw Misshapen(form);
    }

    private static bool IsPlainName(SExprBase code) =>
        code is Symbol { Package: null } name && !name.Name.AsSpan().ContainsAny('.', '<');

    private static EvalException Misshapen(List form)
    {
        if (form.Count != 2
            || form[1] is not VectorValue { Items: [Symbol type, KeywordValue { Name: "as" }, Symbol alias] })
            return Evaluator.Misshapen(Usage, form);

        var corrected = new List([form.First, type, new KeywordValue("as"), alias]);
        return new EvalException(Usage, form.Position)
        {
            Explain = where => new Diagnostic("Wrong part")
            {
                Primary = new Label(form[1].Position, "import takes no vector"),
                Hint = "Write the type and its name without the square brackets:",
                Fixes = FixEdits.Rewrite(where, form, corrected, "Take out the square brackets", Confidence.Certain) is { } fix
                    ? [fix]
                    : []
            }
        };
    }

    public override Step Evaluate(EvalContext context, List list)
    {
        Check(list);
        if (list.Count == 2 && list[1] is List { Count: >= 2, First: Symbol { Package: null } group } members)
            return Step.Value(ImportTypes(context, group, members.Rest));

        if (list.Count == 2 && list[1] is Symbol { Package: null } space)
        {
            var full = context.ExpandAliases(space);
            if (!TypeAliases.IsType(full))
            {
                context.ImportNamespace(space.Name);
                return Step.Value(space);
            }

            return Step.Value(ImportType(context, space, full));
        }

        var (type, alias) = ((Symbol)list[1], (Symbol)list[3]);
        var name = context.ExpandAliases(type);
        DotNet.FindType(name, type.Position);
        Give(context, alias.Name, name, type, alone: false);
        return Step.Value(alias);
    }

    // (import Namespace.Type), with or without the <> or <,> of a generic type, lets the type be written by its name.
    private static Symbol ImportType(EvalContext context, Symbol written, string full)
    {
        if (TypeAliases.OfType(full) is var (name, type))
        {
            Give(context, name, type, written, alone: true);
            return new Symbol(name) { Position = written.Position };
        }

        var generic = full.Contains('<');
        var closed = generic && DotNet.TryFindType(full, out _);
        var message = closed
            ? $"import takes a generic type without its type arguments; to name {written.Name} use :as"
            : generic ? $"Unknown .NET type: {written.Name}" : $"Unknown .NET namespace or type: {written.Name}";
        var short_ = TypeAliases.ShortName(full);
        throw new EvalException(message, written.Position)
        {
            Explain = _ => new Diagnostic(closed ? "A type with its arguments" : "Unknown name")
            {
                Primary = new Label(default, closed ? "this has type arguments" : "nothing in .NET has this name"),
                Hint = closed
                    ? $"Import {full.Split('<')[0]}<> and write {short_}<...>, or name this one, as in (import {full} :as {short_}s)."
                    : "Write the whole name of a namespace or type, as in (import System.Linq) or (import System.Text.StringBuilder)."
            }
        };
    }

    // (import (Namespace Type...)) gives each type the name it has in the namespace, as Clojure's import does. A generic
    // type is imported open, so List stands for List<> and List<Todo> can be written.
    private static List ImportTypes(EvalContext context, Symbol space, List names)
    {
        var imported = new System.Collections.Generic.List<SExprBase>();
        foreach (Symbol name in names)
        {
            var full = $"{context.ExpandAliases(space)}.{name.Name}";
            var found = TypeAliases.Open(full);
            if (found is null) throw new EvalException($"Unknown .NET type: {full}", name.Position);
            Give(context, name.Name, found, name, alone: false);
            imported.Add(name);
        }

        return new List(imported.ToArray());
    }

    // A second type by a name would take it from the first without saying so.
    private static void Give(EvalContext context, string name, string type, Symbol written, bool alone)
    {
        if (context.OwnAlias(name) is { } taken && TypeNaming.Clash(taken, type))
            throw TypeNaming.Clashing(name, taken, type, written, alone);
        context.DefineAlias(name, type);
    }
}
