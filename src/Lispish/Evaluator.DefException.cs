using System.Collections.Concurrent;

using System.Reflection;

namespace Lispish;

// (defexception Name [:base Type] (field...)) makes a .NET exception class, which Name stands for in the current scope.
// A field is a name, which holds any object, or (name Type).
public sealed partial class Evaluator
{
    // Making a class is not free, and it is never unloaded, so those in lib/core are made once for all evaluators. A host
    // can then also catch them whichever evaluator threw.
    private static readonly ConcurrentDictionary<string, Lazy<string>> CoreExceptions = new();

    private bool _loadingCore;

    // What is wrong with how many parts there are, and the kind of each.
    internal static (Symbol Name, bool HasBase) ReadDefexception(List form)
    {
        const string usage = "defexception expects (defexception Name [:base Type] (field...))";
        var hasBase = form.Count == 5 && form[2] is KeywordValue { Name: "base" };
        if (!hasBase && form.Count != 3 || form[1] is not Symbol { Package: null } name
            || form[form.Count - 1] is not (List or NilValue))
            throw Misshapen(usage, form);
        if (hasBase && form[3] is not Symbol { Package: null }) throw Misshapen(usage, form);
        return (name, hasBase);
    }

    internal Symbol EvalDefexception(List form, Environment env)
    {
        var (name, hasBase) = ReadDefexception(form);
        var baseType = typeof(Exception);
        if (hasBase)
        {
            var written = (Symbol)form[3];
            baseType = DotNet.FindType(ExpandTypeName(written, env), written.Position);
            if (!typeof(Exception).IsAssignableFrom(baseType) || baseType.IsSealed)
                throw new EvalException(
                    typeof(Exception).IsAssignableFrom(baseType)
                        ? $"defexception: {DotNet.NameOf(baseType)} is sealed"
                        : $"{DotNet.NameOf(baseType)} is not a type of exception",
                    written.Position);
        }

        if (baseType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Any(m => m.IsAbstract))
            throw new EvalException(
                $"defexception: {DotNet.NameOf(baseType)} has abstract members", form[3].Position);

        RequireBindable(name, env);
        foreach (var part in name.Name.Split('.')) RequireIdentifier(part, name);

        var fields = new System.Collections.Generic.List<(string Name, Type Type)>();
        foreach (var field in form[form.Count - 1] as List ?? List.Empty)
        {
            var (written, typeName) = field switch
            {
                Symbol { Package: null } symbol => (symbol, null),
                List { Count: 2, First: Symbol { Package: null } symbol } pair
                    when pair[1] is Symbol { Package: null } type => (symbol, type),
                _ => throw new EvalException(
                    $"defexception: a field is a name or (name Type), got {field.ToSyntax()}", field.Position)
            };
            RequireIdentifier(written.Name, written);
            if (fields.Any(f => f.Name == written.Name))
                throw new EvalException($"defexception: duplicate field: {written.Name}", written.Position);
            if (baseType.GetMember(written.Name).Length > 0)
                throw new EvalException(
                    $"defexception: {DotNet.NameOf(baseType)} already has a member named {written.Name}",
                    written.Position);

            fields.Add((written.Name, typeName is null
                ? typeof(object)
                : DotNet.FindType(ExpandTypeName(typeName, env), typeName.Position)));
        }

        try
        {
            // The core library's are shared by every evaluator, so they stay.
            var collectible = !_loadingCore && DefaultAssemblyLoadContext == AssemblyLoadContextKind.Collectible;
            string Make() => DotNet.DefineException(name.Name, baseType, fields, collectible);
            env.DefineAlias(name.Name,
                _loadingCore ? CoreExceptions.GetOrAdd(name.Name, _ => new Lazy<string>(Make)).Value : Made(Make()));
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw e.At(form.Position);
        }

        return name;
    }

    // C# has to be able to write the name too.
    private static void RequireIdentifier(string name, Symbol symbol, string form = "defexception")
    {
        if (name.Length == 0 || char.IsDigit(name[0]) || !name.All(c => c == '_' || char.IsLetterOrDigit(c)))
            throw new EvalException($"{form}: {symbol.Name} is not a valid C# name", symbol.Position);
    }
}
